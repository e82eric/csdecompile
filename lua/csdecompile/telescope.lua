-- Decompiled code in Telescope's own pickers: what a language server's
-- references, definitions and the like are listed in.
--
-- Telescope takes what it lists for files: it shows no preview of one that is
-- not on the disk, and writes the whole name out. So three things of it are
-- wrapped, each left as it was for anything that is not decompiled code:
--   a name of decompiled code counts as something there is to preview,
--   its preview is the decompiled text, asked of the decompiler,
--   and it is listed by its type alone.
local uri = require('csdecompile.uri')

local M = {}

local installed = false

local function decompiler()
  return require('csdecompile')
end

local function say(bufnr, opts, message)
  local utils = require('telescope.previewers.utils')
  if opts.winid and vim.api.nvim_win_is_valid(opts.winid) then
    utils.set_preview_message(bufnr, opts.winid, message)
  end
end

-- The lines of a buffer that already holds the decompiled text of a name.
local function loaded_lines(name)
  if vim.fn.bufexists(name) ~= 1 then
    return nil
  end
  local bufnr = vim.uri_to_bufnr(name)
  if not vim.api.nvim_buf_is_loaded(bufnr) or vim.b[bufnr].csdecompile_failed then
    return nil
  end
  return vim.api.nvim_buf_get_lines(bufnr, 0, -1, false)
end

-- Fill a preview buffer with the decompiled text a name stands for. Telescope
-- goes to the entry's line in opts.callback, once the text is there.
function M.preview(name, bufnr, opts)
  opts = opts or {}
  local function show(lines)
    if not vim.api.nvim_buf_is_valid(bufnr) then
      return
    end
    vim.api.nvim_buf_set_lines(bufnr, 0, -1, false, lines)
    pcall(require('telescope.previewers.utils').highlighter, bufnr, 'cs', opts)
    if opts.callback then
      opts.callback(bufnr)
    end
  end

  local lines = loaded_lines(name)
  if lines then
    show(lines)
    return
  end
  local request = decompiler()._decompiledTextRequest(name)
  if request == nil then
    return
  end
  if decompiler()._state.job == nil then
    say(bufnr, opts, 'The decompiler is not running')
    return
  end
  decompiler()._request(request.Command, request.Arguments, function(response)
    vim.schedule(function()
      local text = response and response.Body and response.Body.SourceText
      if type(text) == 'string' then
        show(decompiler()._lines(text))
      elseif vim.api.nvim_buf_is_valid(bufnr) then
        say(bufnr, opts, 'Nothing was decompiled')
      end
    end)
  end, function(message)
    vim.schedule(function()
      if vim.api.nvim_buf_is_valid(bufnr) then
        say(bufnr, opts, tostring(message or 'The decompiler could not answer'))
      end
    end)
  end)
end

-- Wrap Telescope, once. Nothing is done where Telescope is not there.
function M.install()
  if installed then
    return
  end
  local found_entry, from_entry = pcall(require, 'telescope.from_entry')
  local found_previewers, previewers = pcall(require, 'telescope.previewers')
  local found_utils, utils = pcall(require, 'telescope.utils')
  if not (found_entry and found_previewers and found_utils) then
    return
  end
  installed = true

  -- With `validate` an entry has a path only if it is a file that can be read
  local path = from_entry.path
  from_entry.path = function(entry, validate, escape)
    local name = type(entry) == 'table' and (entry.path or entry.filename) or nil
    if validate and type(name) == 'string' and uri.is(name) then
      return path(entry, false, escape)
    end
    return path(entry, validate, escape)
  end

  local maker = previewers.buffer_previewer_maker
  previewers.buffer_previewer_maker = function(filepath, bufnr, opts)
    if type(filepath) == 'string' and uri.is(filepath) then
      return M.preview(filepath, bufnr, opts)
    end
    return maker(filepath, bufnr, opts)
  end

  local transform_path = utils.transform_path
  utils.transform_path = function(opts, name)
    if type(name) == 'string' and uri.is(name) then
      return uri.short(name), {}
    end
    return transform_path(opts, name)
  end
end

return M
