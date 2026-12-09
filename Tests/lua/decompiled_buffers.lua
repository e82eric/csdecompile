-- Run from the root of the repository:
--   nvim --headless -u NONE -l Tests/lua/decompiled_buffers.lua
--
-- The buffers of decompiled code and the language client, against a decompiler
-- that is faked here: no process is started.
local root = vim.fn.getcwd()
local packages = vim.fn.stdpath('data') .. '/site/pack/core/opt/'
vim.opt.rtp:prepend(packages .. 'plenary.nvim')
vim.opt.rtp:prepend(packages .. 'telescope.nvim')
vim.opt.rtp:prepend(root)
vim.cmd('filetype plugin on')

local failed = 0
local function check(what, got, expected)
  if not vim.deep_equal(got, expected) then
    failed = failed + 1
    print(string.format('FAILED %s\n  expected: %s\n  got:      %s\n', what, vim.inspect(expected), vim.inspect(got)))
  end
end

local uri = require('csdecompile.uri')

-- The names -------------------------------------------------------------------

local corelib = [[C:\Program Files\dotnet\shared\System.Private.CoreLib.dll]]
local list = uri.for_type(corelib, 'System.Collections.Generic.List`1')
check('name of a type', list,
  'csdecompile://C:/Program%20Files/dotnet/shared/System.Private.CoreLib.dll/System.Collections.Generic.List%601.cs')
check('type of a name', uri.parse(list),
  { assembly = corelib, type = 'System.Collections.Generic.List`1', kind = uri.Type.Decompiled })
check('short name', uri.short(list), 'System.Collections.Generic.List`1.cs')

local whole = uri.for_assembly(corelib)
check('assembly of a name', uri.parse(whole), { assembly = corelib, kind = uri.Type.DecompiledAssembly })

local share = uri.for_type([[\\server\share\a b\Lib.dll]], 'Lib.<Module>')
check('share of a name', uri.parse(share),
  { assembly = [[\\server\share\a b\Lib.dll]], type = 'Lib.<Module>', kind = uri.Type.Decompiled })

check('not a name', uri.parse([[C:\src\File.cs]]), nil)
check('name of a place', uri.from_location({
  Type = 0, AssemblyFilePath = [[C:\user.dll]], ParentAssemblyFilePath = corelib,
  ContainingTypeFullName = 'System.Collections.Generic.List`1',
}), list)

-- A decompiler that answers from here ------------------------------------------

local csdecompile = require('csdecompile')
csdecompile.Setup({})
csdecompile.loadTimeout = 2000

local requests = {}
local answers = {}
csdecompile._state.StartSent = true
csdecompile._state.job = {
  stdin = {
    write = function(_, text)
      local request = vim.json.decode(text)
      requests[#requests + 1] = request
      local answer = answers[request.Command]
      local body = answer and answer(request.Arguments)
      vim.defer_fn(function()
        csdecompile._onOutput(nil, vim.json.encode({
          Type = 'response', Request_seq = request.Seq, Command = request.Command,
          Success = body ~= nil, Message = body == nil and 'NOT_FOUND' or nil, Body = body,
        }))
      end, 5)
    end,
  },
}

local function text_of(arguments)
  return table.concat({
    '// ' .. arguments.ContainingTypeFullName,
    'class Decompiled',
    '{',
    '  void Run() { }',
    '}',
  }, '\r\n')
end

answers['/decompiledsource'] = function(arguments)
  if arguments.ContainingTypeFullName == 'Missing.Type' then
    return nil
  end
  return {
    SourceText = text_of(arguments),
    Location = {
      Type = 0, Line = arguments.Line, Column = arguments.Column,
      AssemblyFilePath = arguments.AssemblyFilePath, ParentAssemblyFilePath = arguments.ParentAssemblyFilePath,
      ContainingTypeFullName = arguments.ContainingTypeFullName,
    },
  }
end

answers['/decompileassembly'] = function(arguments)
  return { SourceText = '// all of ' .. arguments.AssemblyFilePath }
end

local function wait_for(what, condition)
  if not vim.wait(2000, condition, 10) then
    failed = failed + 1
    print('FAILED waiting for ' .. what)
  end
end

-- A server that is enabled for C# files, as the one for source code is. It
-- must not attach to decompiled code.
vim.lsp.config('for_source', {
  cmd = function()
    return {
      request = function(_, _, callback)
        vim.schedule(function()
          callback(nil, { capabilities = {} })
        end)
        return true, 1
      end,
      notify = function()
        return true
      end,
      is_closing = function()
        return false
      end,
      terminate = function() end,
    }
  end,
  filetypes = { 'cs' },
})
vim.lsp.enable('for_source')

-- Shown by a command -------------------------------------------------------------

csdecompile._openSourceFileOrDecompile({
  Type = 0, Line = 4, Column = 8,
  AssemblyFilePath = [[C:\user.dll]], ParentAssemblyFilePath = corelib,
  ContainingTypeFullName = 'System.Collections.Generic.List`1',
})
wait_for('the type to be shown', function()
  return vim.api.nvim_buf_get_name(0) == list
end)
local shown = vim.api.nvim_get_current_buf()
check('lines', vim.api.nvim_buf_get_lines(shown, 0, -1, false),
  { '// System.Collections.Generic.List`1', 'class Decompiled', '{', '  void Run() { }', '}' })
check('cursor', vim.api.nvim_win_get_cursor(0), { 4, 7 })
check('buftype', vim.bo[shown].buftype, 'nofile')
check('filetype', vim.bo[shown].filetype, 'cs')
check('listed', vim.bo[shown].buflisted, true)
check('asked once', #requests, 1)
check('asked of the assembly that defines the type', requests[1].Arguments.ParentAssemblyFilePath, corelib)

wait_for('the client to attach', function()
  return #vim.lsp.get_clients({ bufnr = shown, name = 'csdecompile' }) == 1
end)
vim.wait(100)
check('no server for source code', #vim.lsp.get_clients({ bufnr = shown, name = 'for_source' }), 0)

-- A request made from it says what it is, from its name
local request = csdecompile._createDecompileRequest('/gotodefinition')
check('request from decompiled code', request.Arguments, {
  FileName = vim.fn.expand('%:p'),
  Type = 0, Line = 4, Column = 8,
  AssemblyFilePath = corelib, ParentAssemblyFilePath = corelib,
  ContainingTypeFullName = 'System.Collections.Generic.List`1',
})

-- Shown again: it is not decompiled again
csdecompile._openSourceFileOrDecompile({
  Type = 0, Line = 2, Column = 1, ParentAssemblyFilePath = corelib,
  ContainingTypeFullName = 'System.Collections.Generic.List`1',
})
check('not asked again', #requests, 1)
check('cursor moved', vim.api.nvim_win_get_cursor(0), { 2, 0 })

-- Loaded by its name ---------------------------------------------------------------

local other = uri.for_type(corelib, 'System.String')
local loaded = vim.fn.bufadd(other)
vim.fn.bufload(loaded)
check('lines of a buffer loaded by name', vim.api.nvim_buf_get_lines(loaded, 0, 2, false),
  { '// System.String', 'class Decompiled' })
check('buftype of a buffer loaded by name', vim.bo[loaded].buftype, 'nofile')
check('filetype of a buffer loaded by name', vim.bo[loaded].filetype, 'cs')

local assembly = vim.fn.bufadd(whole)
vim.fn.bufload(assembly)
check('lines of a whole assembly', vim.api.nvim_buf_get_lines(assembly, 0, -1, false), { '// all of ' .. corelib })

local missing = vim.fn.bufadd(uri.for_type(corelib, 'Missing.Type'))
vim.fn.bufload(missing)
check('lines of what could not be decompiled', vim.api.nvim_buf_get_lines(missing, 0, -1, false),
  { '// Not decompiled: NOT_FOUND' })
check('marked as failed', vim.b[missing].csdecompile_failed, true)

-- The language client ----------------------------------------------------------------

local source_file = vim.fs.normalize(root .. '/README.md')

answers['/gotodefinition'] = function()
  return {
    Locations = {
      { Type = 0, Line = 10, Column = 5, ParentAssemblyFilePath = corelib, ContainingTypeFullName = 'System.String' },
      { Type = 1, Line = 3, Column = 2, FileName = source_file },
    },
  }
end

local function request_sync(method, params)
  local client = vim.lsp.get_clients({ bufnr = shown, name = 'csdecompile' })[1]
  local answer = client:request_sync(method, params, 2000, shown)
  return answer and answer.result, answer and answer.err
end

local at = { textDocument = { uri = vim.uri_from_bufnr(shown) }, position = { line = 3, character = 7 } }
local before = #requests
local definitions = request_sync('textDocument/definition', at)
check('definitions', definitions, {
  { uri = other, range = { start = { line = 9, character = 4 }, ['end'] = { line = 9, character = 4 } } },
  {
    uri = vim.uri_from_fname(source_file),
    range = { start = { line = 2, character = 1 }, ['end'] = { line = 2, character = 1 } },
  },
})
check('place asked about', requests[before + 1].Arguments, {
  Type = 0, Line = 4, Column = 8,
  AssemblyFilePath = corelib, ParentAssemblyFilePath = corelib,
  ContainingTypeFullName = 'System.Collections.Generic.List`1',
})

local member = {
  Name = 'String.Concat(string, string)', Kind = 'Method', ContainerName = 'System.String',
  Location = {
    Type = 0, Line = 20, Column = 24, EndColumn = 30,
    ParentAssemblyFilePath = corelib, ContainingTypeFullName = 'System.String',
  },
}
local member_item = {
  name = 'String.Concat(string, string)', kind = 6, detail = 'System.String', uri = other,
  range = { start = { line = 19, character = 23 }, ['end'] = { line = 19, character = 29 } },
  selectionRange = { start = { line = 19, character = 23 }, ['end'] = { line = 19, character = 29 } },
}

answers['/preparecallhierarchy'] = function()
  return { Calls = { { Member = member, CallSites = {} } } }
end
check('call hierarchy item', request_sync('textDocument/prepareCallHierarchy', at), { member_item })

local caller = {
  Name = 'Program.Main()', Kind = 'Method',
  Location = { Type = 1, Line = 7, Column = 17, EndColumn = 21, FileName = source_file },
}
answers['/incomingcalls'] = function()
  return {
    Calls = {
      {
        Member = caller,
        CallSites = { { Type = 1, Line = 9, Column = 13, EndColumn = 19, FileName = source_file } },
      },
    },
  }
end
before = #requests
check('incoming calls', request_sync('callHierarchy/incomingCalls', { item = member_item }), {
  {
    from = {
      name = 'Program.Main()', kind = 6, uri = vim.uri_from_fname(source_file),
      range = { start = { line = 6, character = 16 }, ['end'] = { line = 6, character = 20 } },
      selectionRange = { start = { line = 6, character = 16 }, ['end'] = { line = 6, character = 20 } },
    },
    fromRanges = { { start = { line = 8, character = 12 }, ['end'] = { line = 8, character = 18 } } },
  },
})
check('item asked about', requests[before + 1].Arguments, {
  Type = 0, Line = 20, Column = 24,
  AssemblyFilePath = corelib, ParentAssemblyFilePath = corelib, ContainingTypeFullName = 'System.String',
})

-- An item in a source file is asked about as a source file is: column from 0
before = #requests
request_sync('callHierarchy/incomingCalls', {
  item = { name = 'x', kind = 6, uri = vim.uri_from_fname(source_file),
    range = { start = { line = 6, character = 16 }, ['end'] = { line = 6, character = 20 } },
    selectionRange = { start = { line = 6, character = 16 }, ['end'] = { line = 6, character = 20 } } },
})
check('source item asked about', requests[before + 1].Arguments,
  { Type = 1, Line = 7, Column = 16, FileName = vim.uri_to_fname(vim.uri_from_fname(source_file)) })

answers['/basemembers'] = function()
  return { Calls = { { Member = member, CallSites = {}, IsInterfaceMember = true } } }
end
check('base members', request_sync('experimental/callHierarchyBaseMembers', { item = member_item }),
  { { item = member_item, interface = true } })

-- No function here: an answer, with nothing in it
answers['/preparecallhierarchy'] = nil
local nothing, why = request_sync('textDocument/prepareCallHierarchy', at)
check('no call hierarchy item', { nothing, why }, {})

if failed > 0 then
  print(failed .. ' failed')
  os.exit(1)
end
print('Decompiled buffer tests passed')
