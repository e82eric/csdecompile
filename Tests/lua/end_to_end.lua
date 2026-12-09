-- The decompiler itself, the buffers of decompiled code, and calls.nvim over them.
--
--   nvim --headless -u NONE -l Tests/lua/end_to_end.lua <plugins> <calls.nvim>    (from the repository's root)
--
-- <plugins> is the directory plenary.nvim and telescope.nvim are in. Needs the Debug build of StdIoHost and the built test solution
-- (AssembliesToTestAgainst), as the integration tests do. calls.nvim is left
-- out, and its part skipped, when it is not given.
local root = vim.fn.getcwd()
vim.opt.rtp:prepend(root)
vim.opt.rtp:prepend(arg[1] .. '/plenary.nvim')
vim.opt.rtp:prepend(arg[1] .. '/telescope.nvim')
local with_calls = arg[2] ~= nil
if with_calls then
  vim.opt.rtp:prepend(arg[2])
end

local function check(ok, what)
  if not ok then
    io.stderr:write('FAILED: ' .. tostring(what) .. '\n')
    pcall(function() require('csdecompile')._state.job:shutdown() end)
    os.exit(1)
  end
end

local function wait(what, done, timeout)
  check(vim.wait(timeout or 60000, done, 20), 'timed out waiting for ' .. what)
end

-- A server for C# source, as the real one is: it must stay out of decompiled code
local attached = {}
vim.lsp.config('for_source', {
  cmd = function()
    return {
      request = function(method, _, callback)
        callback(nil, method == 'initialize' and { capabilities = {} } or nil)
        return true, 1
      end,
      notify = function() return true end,
      is_closing = function() return false end,
      terminate = function() end,
    }
  end,
  filetypes = { 'cs' },
  on_attach = function(_, bufnr) attached[#attached + 1] = vim.api.nvim_buf_get_name(bufnr) end,
})
vim.lsp.enable('for_source')
vim.cmd('filetype on')

local csdecompile = require('csdecompile')
local uri = require('csdecompile.uri')
csdecompile.Setup({})

local library = root .. '\\AssembliesToTestAgainst\\LibraryThatReferencesLibrary\\'
csdecompile.Start(root .. '\\AssembliesToTestAgainst\\LibrariesThatReferenceOtherLibraries.sln')
wait('the solution', function() return csdecompile._state.SolutionLoadingState == 'done' end, 120000)

-- From a call in source, <leader>gd: into the decompiled type
vim.cmd('edit ' .. vim.fn.fnameescape(library .. 'ExternalFindUsagesMethodCaller.cs'))
vim.api.nvim_win_set_cursor(0, { 10, 50 })
csdecompile.StartDecompileGotoDefinition()
wait('the decompiled type', function() return uri.is(vim.api.nvim_buf_get_name(0)) end)
local name = vim.api.nvim_buf_get_name(0)
local parsed = uri.parse(name)
check(parsed.type == 'LibraryThatJustReferencesFramework.ExternalFindUsagesMethodTarget', name)
check(name:match('/LibraryThatJustReferencesFramework%.ExternalFindUsagesMethodTarget%.cs$'), name)
check(vim.bo.buftype == 'nofile' and vim.bo.filetype == 'cs', 'buftype ' .. vim.bo.buftype .. ', filetype ' .. vim.bo.filetype)
check(vim.api.nvim_get_current_line():find('public void ExternalBasicMethod()', 1, true), vim.api.nvim_get_current_line())
check(vim.fn.expand('<cword>') == 'ExternalBasicMethod', 'the cursor is at ' .. vim.fn.expand('<cword>'))
local clients = vim.tbl_map(function(client) return client.name end, vim.lsp.get_clients({ bufnr = 0 }))
check(vim.deep_equal(clients, { 'csdecompile' }), 'servers of the decompiled buffer: ' .. vim.inspect(clients))
for _, file in ipairs(attached) do
  check(not uri.is(file), 'the server for source is attached to ' .. file)
end
check(#attached == 1, 'the server for source is attached to ' .. vim.inspect(attached))

-- In decompiled code the language server's own calls work: the references are
-- in decompiled code and in source
local target = vim.api.nvim_get_current_buf()
local references
vim.lsp.buf_request_all(target, 'textDocument/references',
  function(client)
    local params = vim.lsp.util.make_position_params(0, client.offset_encoding)
    params.context = { includeDeclaration = true }
    return params
  end,
  function(results)
    references = {}
    for _, answered in pairs(results) do
      check(not answered.err, vim.inspect(answered.err))
      vim.list_extend(references, answered.result or {})
    end
  end)
wait('the references', function() return references ~= nil end)
local decompiled, in_source = 0, 0
for _, reference in ipairs(references) do
  if uri.is(reference.uri) then decompiled = decompiled + 1 else in_source = in_source + 1 end
end
check(decompiled >= 2 and in_source >= 1, 'references: ' .. vim.inspect(references))

-- Go to definition of a call in another decompiled type lands in this one
local user = uri.for_type(parsed.assembly, 'LibraryThatJustReferencesFramework.ExternalFindUsagesMethodUser')
vim.cmd('edit ' .. vim.fn.fnameescape(user))
check(vim.api.nvim_buf_line_count(0) > 5, 'the type opened by name is empty')
local row = vim.fn.search('ExternalBasicMethod()', 'w')
check(row > 0, 'no call in the decompiled user')
vim.lsp.buf.definition()
wait('the definition', function() return vim.api.nvim_get_current_buf() == target end)
check(vim.api.nvim_get_current_line():find('public void ExternalBasicMethod()', 1, true), vim.api.nvim_get_current_line())

-- The references in Telescope's own picker, as a mapping of lsp_references
-- gives them: decompiled code is listed by its type, previewed, and gone to
-- Wide enough for Telescope to show a preview
vim.o.columns, vim.o.lines = 200, 50
local action_state = require('telescope.actions.state')
require('telescope.builtin').lsp_references({ previewer = true, jump_type = 'never' })
local prompt
wait('the picker of references', function()
  prompt = vim.api.nvim_get_current_buf()
  return vim.bo[prompt].filetype == 'TelescopePrompt' and action_state.get_selected_entry() ~= nil
end)
local picker = action_state.get_current_picker(prompt)
local function pick(pattern)
  local index = 0
  for entry in picker.manager:iter() do
    if uri.is(entry.filename) and entry.filename:find(pattern, 1, true) then
      picker:set_selection(picker:get_row(index + 1))
      return entry
    end
    index = index + 1
  end
end
local picked
wait('the references in the picker', function()
  picked = pick('ExternalFindUsagesMethodUser')
  return picked ~= nil
end)
local display = picked:display()
check(display:find('^LibraryThatJustReferencesFramework%.ExternalFindUsagesMethodUser%.cs:%d+:%d+'), 'listed as ' .. display)
local function previewed()
  local bufnr = picker.previewer and picker.previewer.state and picker.previewer.state.bufnr
  return bufnr and vim.api.nvim_buf_is_valid(bufnr) and vim.api.nvim_buf_get_lines(bufnr, 0, -1, false) or {}
end
wait('the preview of decompiled code', function()
  return table.concat(previewed(), '\n'):find('class ExternalFindUsagesMethodUser', 1, true) ~= nil
end)
local preview_line = vim.api.nvim_win_get_cursor(picker.previewer.state.winid)[1]
check(preview_line == picked.lnum, 'the preview is at line ' .. preview_line .. ', the reference at ' .. picked.lnum)
require('telescope.actions').select_default(prompt)
wait('the reference that was picked', function() return vim.api.nvim_buf_get_name(0) == picked.filename end)
check(vim.api.nvim_win_get_cursor(0)[1] == picked.lnum, 'went to line ' .. vim.api.nvim_win_get_cursor(0)[1])
check(vim.api.nvim_get_current_line():find('ExternalBasicMethod', 1, true), vim.api.nvim_get_current_line())
-- The prompt was typed into: out of insert mode
vim.api.nvim_feedkeys(vim.api.nvim_replace_termcodes('<Esc>', true, false, true), 'x', false)
vim.api.nvim_set_current_buf(target)
check(vim.fn.search('public void ExternalBasicMethod()', 'w') > 0, 'the declaration is gone')
vim.fn.search('ExternalBasicMethod', 'c')

if not with_calls then
  csdecompile._state.job:shutdown()
  print('End to end tests passed (without calls.nvim)')
  os.exit(0)
end

-- The callers, in calls.nvim: one in decompiled code and one in source
local calls = require('calls')
calls.incoming()
local s = calls._state()
local function tree()
  return vim.api.nvim_buf_get_lines(s.tree_buf, 0, -1, false)
end
wait('the callers', function()
  local rows = tree()
  return #rows >= 3 and not table.concat(rows, '\n'):find('…')
end)
local rows = tree()
check(#rows == 3, vim.inspect(rows))
check(rows[1]:find('ExternalFindUsagesMethodTarget.ExternalBasicMethod()  LibraryThatJustReferencesFramework.ExternalFindUsagesMethodTarget.cs:', 1, true), rows[1])
local all = table.concat(rows, '\n')
check(all:find('ExternalFindUsagesMethodUser.Run()  LibraryThatJustReferencesFramework.ExternalFindUsagesMethodUser.cs:9', 1, true), all)
check(all:find('ExternalFindUsagesMethodCaller.Run()  ', 1, true) and all:find('ExternalFindUsagesMethodCaller.cs:10', 1, true), all)

-- The source of the decompiled caller is the decompiled text, at the call
local function shown()
  return vim.api.nvim_buf_get_lines(vim.api.nvim_win_get_buf(s.preview_win), 0, -1, false)
end
for index, line in ipairs(rows) do
  if line:find('ExternalFindUsagesMethodUser.Run()', 1, true) then
    vim.api.nvim_win_set_cursor(s.tree_win, { index, 0 })
    vim.api.nvim_exec_autocmds('CursorMoved', { buffer = s.tree_buf })
  end
end
local at = vim.api.nvim_win_get_cursor(s.preview_win)[1]
check((shown()[at] or ''):find('new ExternalFindUsagesMethodTarget().ExternalBasicMethod();', 1, true),
  'the source shown: ' .. vim.inspect(shown()[at]))

-- <CR> goes to the call in the decompiled caller
vim.api.nvim_feedkeys(vim.api.nvim_replace_termcodes('<CR>', true, false, true), 'x', false)
check(vim.api.nvim_buf_get_name(0) == user, '<CR> went to ' .. vim.api.nvim_buf_get_name(0))
check(vim.fn.expand('<cword>') == 'ExternalBasicMethod', '<CR> went to ' .. vim.fn.expand('<cword>'))

-- What a decompiled function calls
vim.fn.search('public void Run()', 'w')
vim.fn.search('Run', 'c')
calls.outgoing()
s = calls._state()
wait('the callees', function()
  local found = tree()
  return #found >= 7 and not table.concat(found, '\n'):find('…')
end)
check(#tree() == 7, vim.inspect(tree()))

-- The interface member an implementation in decompiled code implements, among its callers
vim.cmd('close')
vim.cmd('edit ' .. vim.fn.fnameescape(uri.for_type(parsed.assembly, 'LibraryThatJustReferencesFramework.ExternalFindUsagesMethodOfInterfaceImplementation')))
check(vim.fn.search('public void Run2(string p1)', 'w') > 0, 'no Run2(string) in the implementation')
vim.fn.search('Run2', 'c')
calls.incoming()
s = calls._state()
wait('the interface member', function()
  local found = table.concat(tree(), '\n')
  return found:find('(interface member)', 1, true) and not found:find('…')
end)
local member
for _, line in ipairs(tree()) do
  member = member or (line:find('(interface member)', 1, true) and line)
end
check(member:find('ExternalFindUsagesMethodOfInterfaceInterface.Run2(string)', 1, true), member)

csdecompile._state.job:shutdown()
print('End to end tests passed')
os.exit(0)
