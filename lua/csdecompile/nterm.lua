-- The decompiler's lists in nterm pickers, for Neovim running in an nterm pane.
--
--   require('csdecompile.nterm').install()
--
-- After it, everything the plugin shows in a Telescope picker (usages,
-- implementations, members, types, assemblies, NuGet packages, call stacks,
-- solution files) shows in a picker of nterm's instead. Where there is no
-- nterm pane to show one in, each shows in Telescope as it did.
--
--   vim.keymap.set('n', 'grr', function() require('csdecompile.nterm').references() end)
--
-- The usages of what is under the cursor, with the picker up before the
-- decompiler has answered. It is what `grr` wants from decompiled code: a
-- language server's references are places and nothing more, so Neovim loads
-- every document that has one to read its line, and each document of
-- decompiled code is decompiled for that before any row shows. The decompiler
-- says the line with each usage it finds: asked itself, the rows are there as
-- soon as it answers, and a type is decompiled only when a row of it is rested
-- on, for its preview, or gone to.
--
-- The daemon's pickers they show in, each named for what it lists:
--
--   -- nterm-daemon.lua
--   local places = require("nterm.places")
--   References = places.picker { columns = { "Where", "Text" } },
--   Types = places.picker { columns = { "Type", "Namespace", "Where" } },
--   Stacks = places.picker {},
--   Assemblies = places.picker { preview = false, columns = { "Name", "Framework" } },
--   Packages = places.picker { preview = false, columns = { "Package", "Version" } },
--   Choices = places.picker { preview = false },
--
-- A daemon with no picker of a name shows its rows in its picker of places, a
-- line each.
local uri = require('csdecompile.uri')

local M = {}

-- The daemon's pickers: of usages, implementations and members; of types; of
-- call stacks and their frames; of assemblies; of the versions of a package;
-- and of anything else there is to choose from
M.picker = 'References'
M.types_picker = 'Types'
M.stacks_picker = 'Stacks'
M.assemblies_picker = 'Assemblies'
M.packages_picker = 'Packages'
M.choices_picker = 'Choices'

-- A type whose decompiled text is longer than this is previewed as this many
-- lines each side of the usage. The daemon takes a message of a megabyte.
M.max_preview_bytes = 512 * 1024
M.preview_lines_round = 400

local function decompiler()
  return require('csdecompile')
end

-- nterm's picker of places, where there is a pane to show one in
local function nterm_places()
  local found, places = pcall(require, 'nterm.places')
  if found and places.available() then
    return places
  end
  return nil
end

local function text_of(value)
  if type(value) == 'string' then
    return value
  end
  return type(value) == 'number' and tostring(value) or ''
end

-- The place of a usage, as nterm's pickers have one: `name:line:column:`
local function place_of(places, location)
  local name
  if location.Type == uri.Type.SourceCode then
    name = type(location.FileName) == 'string' and location.FileName or nil
  else
    name = uri.from_location(location)
  end
  if not name then
    return nil
  end
  local line = math.max(tonumber(location.Line) or 1, 1)
  local column = math.max(tonumber(location.Column) or 1, 1)
  return places.place(name, line, column), name, line, column
end

-- The row of a place the decompiler found, to which its text and columns are
-- added. A file as it is on the disk is previewed by the daemon, which reads
-- it. Any other asks for its preview: decompiled code, which a buffer holds or
-- nothing has yet, and a file a buffer has changed.
local function place_row(places, location)
  local value, name, line, column = place_of(places, location)
  if not value then
    return nil
  end
  local in_source = location.Type == uri.Type.SourceCode
  local row = { value = value }
  local buffer = places.buffer_of(name)
  if not in_source or (buffer and vim.bo[buffer].modified) then
    row.asks = true
    row.name, row.line, row.buffer = name, line, buffer
  end
  return row, string.format('%s:%d:%d:', in_source and places.short(name) or uri.short(name), line, column), name
end

-- A usage, an implementation or a member: where it is (the type, or the file)
-- and its line
local function usage_row(places, location)
  local row, at, name = place_row(places, location)
  if not row then
    return nil
  end
  local text = places.one_line(text_of(location.SourceText))
  local where = text_of(location.ContainingTypeShortName)
  if where == '' then
    where = location.Type == uri.Type.SourceCode and vim.fn.fnamemodify(name, ':t') or uri.short(name)
  end
  -- All of it, so that what is typed matches the namespace and the line too
  row.text = at .. ' ' .. text
  row.columns = { where, text }
  return row
end

-- A type: its name, its namespace, and the assembly or the file it is in
local function type_row(places, location)
  local row, at = place_row(places, location)
  row = row or {}
  local where
  if location.Type == uri.Type.SourceCode then
    where = string.format('%s:%s:%s', places.short(text_of(location.FileName)), text_of(location.Line), text_of(location.Column))
  else
    where = vim.trim(string.format('%s %s', text_of(location.AssemblyName), text_of(location.AssemblyVersion)))
    if text_of(location.DotNetVersion) ~= '' then
      where = where .. '  .net ' .. text_of(location.DotNetVersion)
    end
  end
  -- The name without its namespace, which has a column of its own
  local name, namespace = text_of(location.ContainingTypeFullName), text_of(location.NamespaceName)
  if namespace ~= '' and name:sub(1, #namespace + 1) == namespace .. '.' then
    name = name:sub(#namespace + 2)
  end
  row.columns = { name, namespace, where }
  row.text = table.concat(row.columns, ' ') .. (at and (' ' .. at) or '')
  return row
end

-- A row that is one line of text
local function line_row(said)
  return function(_, entry)
    return { text = said(entry) }
  end
end

-- What is long is one message to the daemon, which has a size it cannot pass:
-- of text too long for it, the lines round the one to show
local function sized(text, line)
  if #text <= M.max_preview_bytes then
    return text, line
  end
  local lines = vim.split(text, '\n', { plain = true })
  local first = math.max(line - M.preview_lines_round, 1)
  local last = math.min(line + M.preview_lines_round, #lines)
  return table.concat(lines, '\n', first, last), line - first + 1
end

-- What previews the rows that ask. One of a buffer shows what the buffer
-- holds. One of decompiled code no buffer holds has its type decompiled, once:
-- `texts` keeps the text of each by the name of its buffer, so that one that
-- is gone to is not decompiled again. Any other says itself what shows (its
-- `shows`).
local function previewer(csdecompile, texts)
  return function(row, answer)
    if row.shows then
      row.shows(answer)
      return
    end
    local function show(text)
      local shown, line = sized(text, row.line)
      answer({ text = shown, name = uri.short(row.name), extension = 'cs', line = line })
    end
    -- The buffer it had, or one loaded since the rows were made
    local places = nterm_places()
    local buffer = row.buffer or (places and places.buffer_of(row.name))
    if buffer and vim.api.nvim_buf_is_loaded(buffer) then
      show(table.concat(vim.api.nvim_buf_get_lines(buffer, 0, -1, false), '\n'))
      return
    end
    if texts[row.name] then
      show(texts[row.name])
      return
    end
    local asked = csdecompile._decompiledTextRequest(row.name)
    if not asked then
      answer({ error = 'Not decompiled code: ' .. tostring(row.name) })
      return
    end
    csdecompile._request(asked.Command, asked.Arguments, function(response)
      local text = type(response.Body) == 'table' and response.Body.SourceText
      if type(text) ~= 'string' then
        answer({ error = 'Nothing was decompiled' })
        return
      end
      texts[row.name] = table.concat(csdecompile._lines(text), '\n')
      show(texts[row.name])
    end, function(message)
      answer({ error = tostring(message or 'The decompiler could not answer') })
    end)
  end
end

-- Show rows in the daemon's picker of a name, or in its picker of places when
-- it has none of that name. spec is what nterm.places' show takes. Gives back
-- rows(list) and close(message, level).
local function show_in(places, picker, spec)
  local current, given
  local function open(name)
    local made = vim.tbl_extend('force', {}, spec)
    made.picker = name
    made.refused = name and function(_, code)
      if code ~= 'bad_request' then
        return false
      end
      open(nil)
      if given then
        current.rows(given)
      end
      return true
    end or nil
    current = places.show(made)
  end
  open(picker)
  return {
    rows = function(rows)
      given = rows
      current.rows(rows)
    end,
    close = function(message, level) current.close(message, level) end,
  }
end

-- The usages of what is under the cursor, in decompiled code or in a source
-- file. Options: fallback (called in place of the picker when there is no
-- nterm pane to show it in, or the window will not show it; without one the
-- usages show as StartFindUsages shows them), and position.
function M.references(options)
  options = options or {}
  local csdecompile = decompiler()
  if csdecompile._checkNotRunning() then
    return
  end
  local fallback = options.fallback or csdecompile.StartFindUsages
  local places = nterm_places()
  if not places then
    fallback()
    return
  end

  -- Asked for where the cursor is now, before a picker is over it
  local request = csdecompile._createDecompileRequest('/findusages')
  local origin = places.here()
  local texts = {}

  local function choose(value, spec)
    local name = value:match('^(.*):%d+:%d+:$')
    if name and texts[name] and not places.buffer_of(name) then
      csdecompile._textToLoad[name] = texts[name]
    end
    places.go(value, spec.origin, true)
  end

  local current = show_in(places, M.picker, {
    params = places.params(options), rows = true, origin = origin, tag = true,
    preview = previewer(csdecompile, texts), choose = choose, fallback = fallback,
  })

  csdecompile._request(request.Command, request.Arguments, function(response)
    local locations = type(response.Body) == 'table' and response.Body.Locations
    local rows = {}
    for _, location in ipairs(type(locations) == 'table' and locations or {}) do
      rows[#rows + 1] = usage_row(places, location)
    end
    if #rows == 0 then
      current.close('No usages found')
      return
    end
    current.rows(rows)
  end, function(message)
    current.close('Find usages: ' .. tostring(message or 'the decompiler could not answer'), vim.log.levels.WARN)
  end)
end

-- A list the plugin has to choose from, in a picker. shown: picker (the
-- daemon's), row(places, entry) for the row of each, query (what is
-- typed in it to begin with), fallback (when the window will not show it).
-- chosen(entry) is called with the one Enter is pressed on.
local function pick(places, entries, shown, chosen)
  local csdecompile = decompiler()
  local texts = {}
  local rows, entry_of = {}, {}
  for index, entry in ipairs(entries or {}) do
    local row = shown.row(places, entry)
    if row then
      -- A row that is not a place is told from the others by its number
      if not row.value or entry_of[row.value] ~= nil then
        row.value = '#' .. index
      end
      entry_of[row.value] = entry
      rows[#rows + 1] = row
    end
  end
  if #rows == 0 then
    vim.notify('Nothing found')
    return
  end
  local params = places.params({})
  if type(shown.query) == 'string' and shown.query ~= '' then
    params.query = shown.query
  end
  local current = show_in(places, shown.picker, {
    params = params, rows = true, origin = places.here(), fallback = shown.fallback,
    preview = previewer(csdecompile, texts),
    choose = function(value)
      local entry = entry_of[value]
      if entry == nil then
        return
      end
      -- A type that was previewed is shown from the text the preview has
      local name = value:match('^(.*):%d+:%d+:$')
      if name and texts[name] and not places.buffer_of(name) then
        csdecompile._textToLoad[name] = texts[name]
        pcall(vim.fn.bufload, vim.fn.bufadd(name))
      end
      -- After this picker is over: what is chosen may open another
      vim.schedule(function() chosen(entry) end)
    end,
  })
  current.rows(rows)
end

-- The frames of a call stack, as what shows for its row
local function frames_shown(entry)
  return function(answer)
    local lines = {}
    for _, frame in ipairs(entry.frames or {}) do
      lines[#lines + 1] = text_of(frame.str)
    end
    answer({ lines = lines, name = 'Frames', line = 1 })
  end
end

-- The decompiled code of a frame, as what shows for its row
local function frame_shown(command, arguments, name)
  return function(answer)
    local csdecompile = decompiler()
    csdecompile._request(command, arguments, function(response)
      local body = response.Body
      if type(body) ~= 'table' or type(body.SourceText) ~= 'string' then
        answer({ error = 'Nothing was decompiled' })
        return
      end
      local line = type(body.Location) == 'table' and tonumber(body.Location.Line) or 1
      local text
      text, line = sized(table.concat(csdecompile._lines(body.SourceText), '\n'), math.max(line, 1))
      answer({ text = text, name = text_of(name), extension = 'cs', line = line })
    end, function(message)
      answer({ error = tostring(message or 'The decompiler could not answer') })
    end)
  end
end

local installed = false

-- Show what the plugin shows in Telescope in nterm's pickers instead, where
-- Neovim is in an nterm pane. Safe to call more than once.
function M.install()
  if installed then
    return
  end
  installed = true
  local csdecompile = decompiler()
  local telescope = {
    open = csdecompile._openTelescope,
    assemblies = csdecompile._openAssembliesTelescope,
    assemblies_multi = csdecompile._openAssembliesTelescopeMultiSelect,
    solutions = csdecompile._openSolutionTelescope,
  }

  -- How each of the plugin's lists shows, by the function that says how it
  -- shows in Telescope
  local lists = {
    [csdecompile._createUsagesDisplayer] = { picker = 'picker', row = usage_row },
    [csdecompile._createGetAllTypesDisplayer] = { picker = 'types_picker', row = type_row },
    [csdecompile._createUniqTaskCallStackDisplayer] = {
      picker = 'stacks_picker', row = line_row(function(entry) return text_of(entry.tasksStr) end),
    },
    [csdecompile._createUniqCallStackDisplayer] = {
      picker = 'stacks_picker', row = line_row(function(entry) return text_of(entry.threadsStr) end),
    },
    [csdecompile._createUniqCallStackThreadFramesDisplayer] = {
      picker = 'stacks_picker', row = line_row(function(entry) return text_of(entry.str) end),
    },
    [csdecompile._createUniqCallStackThreadDisplayer] = {
      picker = 'choices_picker',
      row = line_row(function(entry) return string.format('OsId: 0x%x ManagedId: 0x%x', entry.OSId, entry.ManagedId) end),
    },
    [csdecompile._createSearchNugetDisplayer] = {
      picker = 'choices_picker', row = line_row(function(entry) return text_of(entry.PackageId) end),
    },
    [csdecompile._createNugetDependencyGroupDisplayer] = {
      picker = 'choices_picker', row = line_row(text_of),
    },
    [csdecompile._createGetNugetVersionsDisplayer] = {
      picker = 'packages_picker',
      row = function(_, entry)
        local columns = { text_of(entry.PackageId), text_of(entry.PackageVersion) }
        return { text = table.concat(columns, ' '), columns = columns }
      end,
    },
  }

  -- What shows for a row, by the previewer it has in Telescope. Places say
  -- their own; with none, nothing shows.
  local function preview_of(previewed, entry)
    if previewed == csdecompile._uniqCallStackPreviewer then
      return frames_shown(entry)
    end
    local frame = type(entry) == 'table' and entry.obj
    if type(frame) ~= 'table' then
      return nil
    end
    if previewed == csdecompile._stackPointerSourcePreviewer then
      return frame_shown('/decompileframe', { StackPointer = frame.StackPointer }, frame.TypeName)
    end
    if previewed == csdecompile._instructionPointerSourcePreviewer then
      if frame.HasInstructionPointer ~= true then
        return function(answer) answer({ text = '', name = '', line = 1 }) end
      end
      return frame_shown('/decompiletaskframe', { InstructionPointer = frame.InstructionPointer }, frame.StateMachineTypeName)
    end
    return nil
  end

  csdecompile._openTelescope = function(data, displayFunc, previewed, onSelection, promptTitle, prompt)
    local function fallback()
      telescope.open(data, displayFunc, previewed, onSelection, promptTitle, prompt)
    end
    local places, list = nterm_places(), lists[displayFunc]
    if not places or not list then
      fallback()
      return
    end
    pick(places, data, {
      picker = M[list.picker], query = prompt, fallback = fallback,
      row = function(_, entry)
        local row = list.row(places, entry)
        local shows = row and preview_of(previewed, entry)
        if shows then
          row.asks, row.shows = true, shows
        end
        return row
      end,
    }, onSelection)
  end

  local function assembly_row(_, entry)
    local columns = { text_of(entry.FullName), text_of(entry.TargetFrameworkId) }
    return { text = table.concat(columns, ' '), columns = columns }
  end

  csdecompile._openAssembliesTelescope = function(data, resultHandler, state)
    local places = nterm_places()
    if not places then
      telescope.assemblies(data, resultHandler, state)
      return
    end
    pick(places, data, {
      picker = M.assemblies_picker, row = assembly_row,
      fallback = function() telescope.assemblies(data, resultHandler, state) end,
    }, function(entry)
      resultHandler(entry.FilePath, entry.FullName, state)
    end)
  end

  -- One assembly: nterm's pickers have no marking of several rows
  csdecompile._openAssembliesTelescopeMultiSelect = function(data, resultHandler, state)
    local places = nterm_places()
    if not places then
      telescope.assemblies_multi(data, resultHandler, state)
      return
    end
    pick(places, data, {
      picker = M.assemblies_picker, row = assembly_row,
      fallback = function() telescope.assemblies_multi(data, resultHandler, state) end,
    }, function(entry)
      resultHandler({ { value = entry } }, state)
    end)
  end

  csdecompile._openSolutionTelescope = function(data, ...)
    local places = nterm_places()
    if not places then
      telescope.solutions(data, ...)
      return
    end
    local rest = { ... }
    pick(places, data, {
      picker = M.choices_picker, row = line_row(text_of),
      fallback = function() telescope.solutions(data, unpack(rest)) end,
    }, function(path)
      csdecompile.Start(path)
    end)
  end
end

return M
