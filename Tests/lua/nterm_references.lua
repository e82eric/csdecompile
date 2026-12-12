-- The usages in nterm's picker: rows from what the decompiler answers, with no
-- buffer loaded for them, and a type decompiled only for its preview.
--
--   nvim --headless -u NONE -l Tests/lua/nterm_references.lua <plugins>    (from the repository's root)
--
-- <plugins> is the directory plenary.nvim and telescope.nvim are in. nterm and
-- the decompiler are both stood in for here.
vim.opt.rtp:prepend(vim.fn.getcwd())
vim.opt.rtp:prepend(arg[1] .. '/plenary.nvim')
vim.opt.rtp:prepend(arg[1] .. '/telescope.nvim')

local function check(ok, what)
  if not ok then
    io.stderr:write('FAILED: ' .. tostring(what) .. '\n')
    os.exit(1)
  end
end

local function wait(what, done)
  check(vim.wait(5000, done, 10), 'timed out waiting for ' .. what)
end

-- nterm's picker of places, as far as it is used ---------------------------------

local available = true
local shown = {} -- each picker shown: its spec, the rows given, what it was closed with
local places = {}
package.preload['nterm.places'] = function() return places end

function places.available() return available end
function places.here()
  return { win = vim.api.nvim_get_current_win(), buf = vim.api.nvim_get_current_buf() }
end
function places.params(options) return { cwd = vim.fn.getcwd(), position = options.position } end
function places.place(path, line, column) return string.format('%s:%d:%d:', path, line or 1, column or 1) end
function places.one_line(text) return vim.trim(((text or ''):gsub('%s+', ' '))) end
function places.short(path) return vim.fn.fnamemodify(path, ':t') end
function places.buffer_of(path)
  if vim.fn.bufexists(path) ~= 1 then
    return nil
  end
  local buf = vim.fn.bufnr(path)
  return buf > 0 and vim.api.nvim_buf_is_loaded(buf) and buf or nil
end
function places.description(buf, line) return 'buffer ' .. buf .. ' line ' .. line end
function places.go(value, origin)
  local path, line, column = value:match('^(.*):(%d+):(%d+):$')
  local buf = vim.fn.bufadd(path)
  vim.api.nvim_win_set_buf(origin.win, buf)
  vim.api.nvim_win_set_cursor(origin.win, { tonumber(line), tonumber(column) - 1 })
end
function places.show(spec)
  local picker = { spec = spec }
  shown[#shown + 1] = picker
  return {
    rows = function(rows) picker.rows = rows end,
    close = function(message) picker.closed = message or true end,
  }
end

-- A decompiler that answers from here ------------------------------------------

local csdecompile = require('csdecompile')
local uri = require('csdecompile.uri')
csdecompile.Setup({})
csdecompile.loadTimeout = 2000

local library = [[C:\lib\Library.dll]]
local texts = {
  ['Lib.Target'] = 'namespace Lib;\r\n\r\npublic class Target\r\n{\r\n  public void Run() {}\r\n}',
  ['Lib.User'] = 'namespace Lib;\r\n\r\npublic class User\r\n{\r\n  void Go() { new Target().Run(); }\r\n}',
  ['Lib.Other`1'] = 'namespace Lib;\r\n\r\npublic class Other<T>\r\n{\r\n  void Go() { new Target().Run(); }\r\n}',
}
local function decompiled(type_name, short, line, column, text)
  return {
    Type = 0, AssemblyFilePath = library, ParentAssemblyFilePath = library,
    ContainingTypeFullName = type_name, ContainingTypeShortName = short,
    Line = line, Column = column, SourceText = text,
  }
end
local usages = {
  decompiled('Lib.User', 'User', 5, 28, 'void Go() { new Target().Run(); }'),
  decompiled('Lib.Other`1', 'Other', 5, 28, 'void Go() { new Target().Run(); }'),
  decompiled('Lib.Target', 'Target', 5, 15, 'public void Run() {}'),
  { Type = 1, FileName = [[C:\src\App\Caller.cs]], ContainingTypeShortName = 'Caller', Line = 12, Column = 9,
    SourceText = '    target.Run();' },
}

local requests = {}
csdecompile._state.StartSent = true
csdecompile._state.job = {
  stdin = {
    write = function(_, text)
      local request = vim.json.decode(text)
      requests[#requests + 1] = request
      local body
      if request.Command == '/findusages' then
        body = { Locations = usages }
      elseif request.Command == '/decompileframe' then
        body = { Location = decompiled('Lib.User', 'User', 5, 28), SourceText = texts['Lib.User'] }
      elseif request.Command == '/decompiledsource' then
        local source = texts[request.Arguments.ContainingTypeFullName]
        body = source and { SourceText = source } or nil
      end
      vim.defer_fn(function()
        csdecompile._onOutput(nil, vim.json.encode({
          Type = 'response', Request_seq = request.Seq, Command = request.Command,
          Success = body ~= nil, Message = body == nil and 'NOT_FOUND' or nil, Body = body,
        }))
      end, 5)
    end,
  },
}
local function count(command)
  local found = 0
  for _, request in ipairs(requests) do
    found = found + (request.Command == command and 1 or 0)
  end
  return found
end

-- From the declaration, in decompiled code that is open ---------------------------

local target = uri.for_type(library, 'Lib.Target')
vim.cmd('edit ' .. vim.fn.fnameescape(target))
check(vim.api.nvim_buf_line_count(0) == 6, 'the type did not load')
check(count('/decompiledsource') == 1, 'decompiled ' .. count('/decompiledsource') .. ' times to open one type')
vim.api.nvim_win_set_cursor(0, { 5, 14 })
local loaded_before = #vim.tbl_filter(vim.api.nvim_buf_is_loaded, vim.api.nvim_list_bufs())

local references = require('csdecompile.nterm').references
references()
check(#shown == 1, 'pickers shown: ' .. #shown)
-- Shown at once, before the decompiler has answered
check(shown[1].rows == nil, 'the picker had rows before the decompiler answered')
check(shown[1].spec.picker == 'References', 'picker: ' .. tostring(shown[1].spec.picker))
wait('the rows', function() return shown[1].rows ~= nil end)

local asked = requests[#requests]
check(asked.Command == '/findusages', asked.Command)
check(asked.Arguments.Type == 0 and asked.Arguments.ContainingTypeFullName == 'Lib.Target'
  and asked.Arguments.Line == 5 and asked.Arguments.Column == 15, vim.inspect(asked.Arguments))

local rows = shown[1].rows
check(#rows == 4, 'rows: ' .. #rows)
local user, other, own, source = rows[1], rows[2], rows[3], rows[4]
check(vim.deep_equal(user.columns, { 'User', 'void Go() { new Target().Run(); }' }), vim.inspect(user.columns))
check(user.text == 'Lib.User.cs:5:28: void Go() { new Target().Run(); }', user.text)
check(user.value == uri.for_type(library, 'Lib.User') .. ':5:28:', user.value)
check(user.asks == true and user.description == nil, 'a type that is not loaded does not ask for its preview')
check(other.text:find('^Lib%.Other`1%.cs:5:28: '), other.text)
-- The type that is open shows as it is in its buffer
check(own.asks == true and own.description == nil and own.buffer == vim.fn.bufnr(target), vim.inspect(own))
do
  local decompiled_before, told = count('/decompiledsource'), nil
  shown[1].spec.preview(own, function(answer) told = answer end)
  check(told and told.line == 5 and told.text == texts['Lib.Target']:gsub('\r\n', '\n'), vim.inspect(told))
  check(count('/decompiledsource') == decompiled_before, 'a type a buffer holds was decompiled for its preview')
end
-- A source file is a place on the disk
check(source.value == [[C:\src\App\Caller.cs:12:9:]], source.value)
check(vim.deep_equal(source.columns, { 'Caller', 'target.Run();' }), vim.inspect(source.columns))
check(source.asks == nil and source.description == nil, vim.inspect(source))

-- Nothing was loaded or decompiled to make the rows
check(#vim.tbl_filter(vim.api.nvim_buf_is_loaded, vim.api.nvim_list_bufs()) == loaded_before, 'a buffer was loaded for the rows')
check(count('/decompiledsource') == 1, 'a type was decompiled for the rows')

-- A type is decompiled when a row of it is rested on, once
local answered
shown[1].spec.preview(user, function(answer) answered = answer end)
wait('the preview', function() return answered ~= nil end)
check(answered.text == texts['Lib.User']:gsub('\r\n', '\n'), vim.inspect(answered.text))
check(answered.line == 5 and answered.extension == 'cs' and answered.name == 'Lib.User.cs', vim.inspect(answered))
check(count('/decompiledsource') == 2, 'decompiled for the preview: ' .. count('/decompiledsource') - 1)
answered = nil
shown[1].spec.preview(user, function(answer) answered = answer end)
check(answered ~= nil and count('/decompiledsource') == 2, 'the same type was decompiled again for its preview')

-- Of a type too long for one message, the lines round the usage
local nterm = require('csdecompile.nterm')
nterm.max_preview_bytes, nterm.preview_lines_round = 10, 1
answered = nil
shown[1].spec.preview(user, function(answer) answered = answer end)
check(answered.text == '{\n  void Go() { new Target().Run(); }\n}' and answered.line == 2, vim.inspect(answered))
nterm.max_preview_bytes, nterm.preview_lines_round = 512 * 1024, 400

-- A type that cannot be decompiled says so
answered = nil
shown[1].spec.preview({ name = uri.for_type(library, 'Lib.Gone'), line = 1 }, function(answer) answered = answer end)
wait('the preview that fails', function() return answered ~= nil end)
check(answered.error == 'NOT_FOUND', vim.inspect(answered))

-- Going to a usage whose type was previewed does not decompile it again
shown[1].spec.choose(user.value, shown[1].spec)
check(vim.api.nvim_buf_get_name(0) == uri.for_type(library, 'Lib.User'), vim.api.nvim_buf_get_name(0))
check(vim.api.nvim_get_current_line() == '  void Go() { new Target().Run(); }', vim.api.nvim_get_current_line())
check(vim.deep_equal(vim.api.nvim_win_get_cursor(0), { 5, 27 }), vim.inspect(vim.api.nvim_win_get_cursor(0)))
check(vim.bo.buftype == 'nofile' and vim.bo.filetype == 'cs', 'not a buffer of decompiled code')
check(count('/decompiledsource') == 3, 'decompiled again to go there') -- 3: the one that failed

-- One that was not previewed is decompiled when it is gone to
shown[1].spec.choose(other.value, shown[1].spec)
check(vim.api.nvim_buf_get_name(0) == uri.for_type(library, 'Lib.Other`1'), vim.api.nvim_buf_get_name(0))
check(vim.api.nvim_buf_line_count(0) == 6 and count('/decompiledsource') == 4, 'the type gone to did not load')

-- A daemon with no picker of usages: they show in its picker of places ----------

shown = {}
references({ position = 'cursor' })
wait('the rows', function() return shown[1].rows ~= nil end)
check(shown[1].spec.params.position == 'cursor', vim.inspect(shown[1].spec.params))
check(shown[1].spec.refused('no such picker', 'not_allowed') == false, 'saw to a refusal that is not for the picker')
check(#shown == 1, 'opened another picker for a refusal that is not for the picker')
check(shown[1].spec.refused('no such picker', 'bad_request') == true, 'did not see to the missing picker')
check(#shown == 2 and shown[2].spec.picker == nil, 'the picker of places was not opened in its place')
check(shown[2].rows == shown[1].rows, 'the picker of places was not given the rows')
check(shown[2].spec.refused == nil, 'the picker of places would be opened in its own place')

-- Refused before the decompiler answered: the rows go to the picker of places
shown = {}
references()
shown[1].spec.refused('no such picker', 'bad_request')
check(#shown == 2 and shown[2].rows == nil, vim.inspect(#shown))
wait('the rows', function() return shown[2].rows ~= nil end)
check(shown[1].rows == nil, 'the rows went to the picker that was refused')

-- No usages: the picker closes, saying so
shown = {}
local kept = usages
usages = {}
references()
wait('the picker to close', function() return shown[1].closed ~= nil end)
check(shown[1].closed == 'No usages found', tostring(shown[1].closed))
usages = kept

-- No nterm pane to show a picker in --------------------------------------------

available = false
shown = {}
local fell_back = 0
references({ fallback = function() fell_back = fell_back + 1 end })
check(fell_back == 1 and #shown == 0, 'did not fall back with no pane')
local found_usages = csdecompile.StartFindUsages
local started = 0
csdecompile.StartFindUsages = function() started = started + 1 end
references()
check(started == 1 and #shown == 0, 'did not show the usages as StartFindUsages does')
csdecompile.StartFindUsages = found_usages


-- Everything else the plugin lists, in nterm's pickers ---------------------------

available = true
nterm.install()
nterm.install()

-- Usages as <leader>fu asks for them: the same rows, in the same picker
shown = {}
texts['Lib.Fresh'] = 'namespace Lib;\r\n\r\npublic class Fresh\r\n{\r\n  void Go() { new Target().Run(); }\r\n}'
csdecompile.HandleUsages({ Body = { Locations = {
  decompiled('Lib.Fresh', 'Fresh', 5, 28, 'void Go() { new Target().Run(); }'),
  decompiled('Lib.User', 'User', 5, 28, 'void Go() { new Target().Run(); }'),
} } })
check(#shown == 1 and shown[1].spec.picker == 'References', 'usages did not show in the picker of usages')
local fresh = shown[1].rows[1]
check(#shown[1].rows == 2 and vim.deep_equal(fresh.columns, { 'Fresh', 'void Go() { new Target().Run(); }' }), vim.inspect(shown[1].rows))
check(fresh.asks == true and fresh.buffer == nil and shown[1].rows[2].buffer ~= nil, 'the rows do not say which types are loaded')
check(fresh.description == nil and shown[1].rows[2].description == nil, 'a row names a file written for its preview')
local before = count('/decompiledsource')
answered = nil
shown[1].spec.preview(fresh, function(answer) answered = answer end)
wait('the preview', function() return answered ~= nil end)
check(answered.line == 5 and answered.name == 'Lib.Fresh.cs', vim.inspect(answered))
shown[1].spec.choose(fresh.value, shown[1].spec)
wait('the usage to be gone to', function() return vim.api.nvim_buf_get_name(0) == uri.for_type(library, 'Lib.Fresh') end)
check(vim.api.nvim_get_current_line() == '  void Go() { new Target().Run(); }', vim.api.nvim_get_current_line())
check(count('/decompiledsource') == before + 1, 'the type was decompiled again to go to it')

-- Types, in columns
shown = {}
csdecompile.HandleGetAllTypes({ Body = { Locations = {
  { Type = 0, AssemblyFilePath = library, ParentAssemblyFilePath = library, ContainingTypeFullName = 'Lib.User',
    NamespaceName = 'Lib', AssemblyName = 'Library', AssemblyVersion = '1.2.0.0', DotNetVersion = '8.0', Line = 3, Column = 14 },
  { Type = 1, FileName = [[C:\src\App\Caller.cs]], ContainingTypeFullName = 'App.Caller', NamespaceName = 'App', Line = 4, Column = 13 },
} } })
check(shown[1].spec.picker == 'Types', tostring(shown[1].spec.picker))
check(vim.deep_equal(shown[1].rows[1].columns, { 'User', 'Lib', 'Library 1.2.0.0  .net 8.0' }), vim.inspect(shown[1].rows[1].columns))
check(vim.deep_equal(shown[1].rows[2].columns, { 'Caller', 'App', 'Caller.cs:4:13' }), vim.inspect(shown[1].rows[2].columns))
check(shown[1].rows[2].value == [[C:\src\App\Caller.cs:4:13:]], shown[1].rows[2].value)

-- The versions of a package: what is chosen is what the plugin gave, and what
-- it has typed to begin with is typed
shown = {}
local versions = { { PackageId = 'Lib', PackageVersion = '2.0.0' }, { PackageId = 'Lib', PackageVersion = '1.0.0' } }
local chose
csdecompile._openTelescope(versions, csdecompile._createGetNugetVersionsDisplayer, nil, function(entry) chose = entry end, 'Nuget Versions', '1.0')
check(shown[1].spec.picker == 'Packages' and shown[1].spec.params.query == '1.0', vim.inspect(shown[1].spec.params))
check(vim.deep_equal(shown[1].rows[2].columns, { 'Lib', '1.0.0' }) and shown[1].rows[2].asks == nil, vim.inspect(shown[1].rows[2]))
shown[1].spec.choose(shown[1].rows[2].value, shown[1].spec)
wait('the choice', function() return chose ~= nil end)
check(chose == versions[2], vim.inspect(chose))

-- Assemblies: one is chosen, also where Telescope lets several be marked
shown = {}
local assemblies = { { FullName = 'Library, Version=1.2.0.0', TargetFrameworkId = '.NETCoreApp,Version=v8.0', FilePath = library } }
local path, full_name
csdecompile._openAssembliesTelescope(assemblies, function(file, name) path, full_name = file, name end)
check(shown[1].spec.picker == 'Assemblies', tostring(shown[1].spec.picker))
check(vim.deep_equal(shown[1].rows[1].columns, { 'Library, Version=1.2.0.0', '.NETCoreApp,Version=v8.0' }), vim.inspect(shown[1].rows[1].columns))
shown[1].spec.choose(shown[1].rows[1].value, shown[1].spec)
wait('the assembly', function() return path ~= nil end)
check(path == library and full_name == 'Library, Version=1.2.0.0', tostring(path))
shown = {}
local several, state
csdecompile._openAssembliesTelescopeMultiSelect(assemblies, function(chosen, with) several, state = chosen, with end, 'kept')
shown[1].spec.choose(shown[1].rows[1].value, shown[1].spec)
wait('the assemblies', function() return several ~= nil end)
check(#several == 1 and several[1].value == assemblies[1] and state == 'kept', vim.inspect(several))

-- Call stacks show their frames; a frame shows its code, decompiled when it is rested on
shown = {}
local frames = { { str = '0x10 0x20 0x30 Lib.User.Go', obj = { StackPointer = 16, TypeName = 'Lib.User' } } }
local stacks = { { threadsStr = 'NumberOfThreads:1 Threads: 0x1', threads = {}, frames = frames } }
csdecompile._openTelescope(stacks, csdecompile._createUniqCallStackDisplayer, csdecompile._uniqCallStackPreviewer, function() end, 'Uniq Call Stacks')
check(shown[1].spec.picker == 'Stacks' and shown[1].rows[1].text == stacks[1].threadsStr, vim.inspect(shown[1].rows))
answered = nil
shown[1].spec.preview(shown[1].rows[1], function(answer) answered = answer end)
check(answered and vim.deep_equal(answered.lines, { frames[1].str }), vim.inspect(answered))
shown = {}
csdecompile._openTelescope(frames, csdecompile._createUniqCallStackThreadFramesDisplayer, csdecompile._stackPointerSourcePreviewer, function() end, 'Frames')
check(shown[1].rows[1].asks == true and count('/decompileframe') == 0, 'a frame was decompiled before it was rested on')
answered = nil
shown[1].spec.preview(shown[1].rows[1], function(answer) answered = answer end)
wait('the frame', function() return answered ~= nil end)
check(requests[#requests].Arguments.StackPointer == 16, vim.inspect(requests[#requests]))
check(answered.line == 5 and answered.name == 'Lib.User' and answered.text == texts['Lib.User']:gsub('\r\n', '\n'), vim.inspect(answered))

-- Solution files: the one chosen is started
shown = {}
local start, solution = csdecompile.Start, nil
csdecompile.Start = function(file) solution = file end
csdecompile._openSolutionTelescope({ [[C:\src\One.sln]], [[C:\src\Two.sln]] })
check(shown[1].spec.picker == 'Choices' and shown[1].rows[2].text == [[C:\src\Two.sln]], vim.inspect(shown[1].rows))
shown[1].spec.choose(shown[1].rows[2].value, shown[1].spec)
wait('the solution', function() return solution ~= nil end)
check(solution == [[C:\src\Two.sln]], tostring(solution))
csdecompile.Start = start

print('nterm references tests passed')
