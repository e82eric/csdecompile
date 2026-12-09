-- The decompiler as a language server, for the buffers of decompiled code.
--
-- Neovim is given a client that runs here, in Lua, and answers by asking the
-- decompiler what it is asked itself. So in decompiled code the keys that go
-- through a language server work as they do in source: go to definition,
-- references, implementations, and the call hierarchy.
--
-- It answers for a place in a source file too, but is attached only to the
-- buffers of decompiled code: a source file has its own server. A place in a
-- source file is asked about when it is in an answer that was given here, as
-- the callers of a decompiled function that are in the solution are.
--
-- Besides what the protocol has, it answers `experimental/callHierarchyBaseMembers`
-- (and says so in its capabilities, under experimental.callHierarchyBaseMembers):
-- the members a function implements or overrides. Params: { item = a call
-- hierarchy item }. Result: a list of { item = a call hierarchy item,
-- interface = whether it is a member of an interface }.
local uri = require('csdecompile.uri')

local M = {}

M.name = 'csdecompile'

local ENCODING = 'utf-16'

-- Kinds of the protocol's SymbolKind, by what the decompiler calls a member.
local kinds = { Method = 6, Property = 7, Field = 8, Constructor = 9, Event = 24 }

local function decompiler()
  return require('csdecompile')
end

-- What the decompiler is asked about a place of a document.
local function arguments_of(document, position)
  local parsed = uri.parse(document)
  if parsed then
    -- Decompiled text is asked about by line and column, both from 1
    return {
      Type = parsed.kind,
      AssemblyFilePath = parsed.assembly,
      ParentAssemblyFilePath = parsed.assembly,
      ContainingTypeFullName = parsed.type,
      Line = position.line + 1,
      Column = position.character + 1,
    }
  end
  -- A source file by line from 1 and column from 0
  return {
    Type = uri.Type.SourceCode,
    FileName = vim.uri_to_fname(document),
    Line = position.line + 1,
    Column = position.character,
  }
end

-- The document and the range of a place the decompiler answered with. Where
-- it ends is used only `with_end`: what a search found may end on a later line.
local function place_of(location, with_end)
  local document
  if location.Type == uri.Type.SourceCode then
    if type(location.FileName) ~= 'string' then
      return nil
    end
    document = vim.uri_from_fname(location.FileName)
  else
    document = uri.from_location(location)
  end
  if not document then
    return nil
  end
  local line = math.max((tonumber(location.Line) or 1) - 1, 0)
  local from = math.max((tonumber(location.Column) or 1) - 1, 0)
  local to = from
  if with_end and tonumber(location.EndColumn) and location.EndColumn - 1 > from then
    to = location.EndColumn - 1
  end
  return document, { start = { line = line, character = from }, ['end'] = { line = line, character = to } }
end

local function locations_of(response)
  local found = {}
  local body = response.Body
  if type(body) ~= 'table' or type(body.Locations) ~= 'table' then
    return found
  end
  for _, location in ipairs(body.Locations) do
    local document, range = place_of(location)
    if document then
      found[#found + 1] = { uri = document, range = range }
    end
  end
  return found
end

local function item_of(member)
  if type(member) ~= 'table' or type(member.Location) ~= 'table' then
    return nil
  end
  local document, range = place_of(member.Location, true)
  if not document then
    return nil
  end
  local item = {
    name = member.Name,
    kind = kinds[member.Kind] or kinds.Method,
    uri = document,
    range = range,
    selectionRange = range,
  }
  if type(member.ContainerName) == 'string' then
    item.detail = member.ContainerName
  end
  return item
end

local function calls_of(response)
  local body = response.Body
  return type(body) == 'table' and type(body.Calls) == 'table' and body.Calls or {}
end

-- Ask the decompiler: done(nil, answer), or done(why not).
local function ask(command, arguments, done)
  local csdecompile = decompiler()
  if not csdecompile._state.StartSent then
    done({ code = -32803, message = 'The decompiler is not running (:StartDecompiler)' })
    return
  end
  csdecompile._request(command, arguments, function(response)
    done(nil, response)
  end, function(message)
    done({ code = -32803, message = message or (command .. ' failed') })
  end)
end

-- The places a command of the decompiler finds for a place.
local function places(command)
  return function(params, done)
    ask(command, arguments_of(params.textDocument.uri, params.position), function(err, response)
      -- Nothing to go to here is an answer, not a failure
      done(nil, err and {} or locations_of(response))
    end)
  end
end

-- The calls of an item, one way: `named` is where an answer of the protocol
-- names the other function.
local function calls(command, named)
  return function(params, done)
    local item = params.item
    local at = (item.selectionRange or item.range).start
    ask(command, arguments_of(item.uri, at), function(err, response)
      if err then
        done(err)
        return
      end
      local found = {}
      for _, call in ipairs(calls_of(response)) do
        local other = item_of(call.Member)
        if other then
          local ranges = {}
          for _, site in ipairs(type(call.CallSites) == 'table' and call.CallSites or {}) do
            local _, range = place_of(site, true)
            if range then
              ranges[#ranges + 1] = range
            end
          end
          found[#found + 1] = { [named] = other, fromRanges = ranges }
        end
      end
      done(nil, found)
    end)
  end
end

local handlers = {}

handlers['initialize'] = function(_, done)
  done(nil, {
    capabilities = {
      positionEncoding = ENCODING,
      definitionProvider = true,
      referencesProvider = true,
      implementationProvider = true,
      callHierarchyProvider = true,
      experimental = { callHierarchyBaseMembers = true },
    },
    serverInfo = { name = M.name },
  })
end

handlers['shutdown'] = function(_, done)
  done(nil, nil)
end

handlers['textDocument/definition'] = places('/gotodefinition')
handlers['textDocument/references'] = places('/findusages')
handlers['textDocument/implementation'] = places('/findimplementations')

handlers['textDocument/prepareCallHierarchy'] = function(params, done)
  ask('/preparecallhierarchy', arguments_of(params.textDocument.uri, params.position), function(err, response)
    local items = {}
    for _, call in ipairs(err and {} or calls_of(response)) do
      items[#items + 1] = item_of(call.Member)
    end
    -- No function here is an answer, not a failure
    done(nil, #items > 0 and items or nil)
  end)
end

handlers['callHierarchy/incomingCalls'] = calls('/incomingcalls', 'from')
handlers['callHierarchy/outgoingCalls'] = calls('/outgoingcalls', 'to')

handlers['experimental/callHierarchyBaseMembers'] = function(params, done)
  local item = params.item
  local at = (item.selectionRange or item.range).start
  ask('/basemembers', arguments_of(item.uri, at), function(err, response)
    local found = {}
    for _, call in ipairs(err and {} or calls_of(response)) do
      local base = item_of(call.Member)
      if base then
        found[#found + 1] = { item = base, interface = call.IsInterfaceMember == true }
      end
    end
    done(nil, found)
  end)
end

-- What Neovim talks to in place of a server's process.
local function connect(dispatchers)
  local closing = false
  local last = 0
  return {
    request = function(method, params, callback, sent)
      last = last + 1
      local id = last
      local handler = handlers[method]
      vim.schedule(function()
        if closing then
          return
        end
        if not handler then
          callback({ code = -32601, message = 'The decompiler does not answer ' .. method })
          return
        end
        local answered, why = pcall(handler, params or {}, function(err, result)
          vim.schedule(function()
            callback(err, result)
          end)
        end)
        if not answered then
          callback({ code = -32603, message = tostring(why) })
        end
      end)
      if sent then
        sent(id)
      end
      return true, id
    end,
    notify = function(method)
      if method == 'exit' then
        closing = true
        dispatchers.on_exit(0, 0)
      end
      return true
    end,
    is_closing = function()
      return closing
    end,
    terminate = function()
      closing = true
    end,
  }
end

-- Attach the client to a buffer of decompiled code, starting it the first time.
function M.attach(bufnr)
  return vim.lsp.start({
    name = M.name,
    cmd = connect,
  }, {
    bufnr = bufnr,
    silent = true,
    reuse_client = function(client)
      return client.name == M.name
    end,
  })
end

-- For tests: what answers a method.
M._handlers = handlers
M._arguments_of = arguments_of
M._place_of = place_of

return M
