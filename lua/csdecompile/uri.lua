-- The name of a buffer of decompiled code:
--
--   csdecompile://<assembly path>/<Namespace.Type>.cs    a type
--   csdecompile://<assembly path>/--assembly--.cs        a whole assembly
--
-- The assembly is the one that defines the type. The name alone says what the
-- buffer holds, so it can be filled without having been opened before: by the
-- decompiler's own commands, or by anything else that is handed the name (a
-- language client that is told to go there, a plugin that previews it).
local M = {}

M.scheme = 'csdecompile'
M.pattern = M.scheme .. '://*'

local PREFIX = M.scheme .. '://'
local ASSEMBLY_TAIL = '--assembly--'

M.Type = { Decompiled = 0, SourceCode = 1, DecompiledAssembly = 2 }

-- Everything but what reads the same in a URI and in the name of a buffer.
local function encode(text)
  return (text:gsub('[^%w%-_.~:]', function(char)
    return string.format('%%%02X', char:byte())
  end))
end

local function decode(text)
  return (text:gsub('%%(%x%x)', function(hex)
    return string.char(tonumber(hex, 16))
  end))
end

local function encode_path(path)
  path = path:gsub('\\', '/')
  local parts = {}
  for part in path:gmatch('[^/]+') do
    parts[#parts + 1] = encode(part)
  end
  -- A path on a share (\\server\share) keeps the slashes it starts with
  return path:match('^/*') .. table.concat(parts, '/')
end

-- The name for a type of an assembly.
function M.for_type(assemblyFilePath, typeFullName)
  return PREFIX .. encode_path(assemblyFilePath) .. '/' .. encode(typeFullName) .. '.cs'
end

-- The name for a whole assembly.
function M.for_assembly(assemblyFilePath)
  return PREFIX .. encode_path(assemblyFilePath) .. '/' .. ASSEMBLY_TAIL .. '.cs'
end

-- The name for a place the decompiler answered with, or nil when the place does
-- not say what it is in.
function M.from_location(location)
  local assembly = location.ParentAssemblyFilePath
  if type(assembly) ~= 'string' or assembly == '' then
    assembly = location.AssemblyFilePath
  end
  if type(assembly) ~= 'string' or assembly == '' then
    return nil
  end
  if location.Type == M.Type.DecompiledAssembly then
    return M.for_assembly(assembly)
  end
  if type(location.ContainingTypeFullName) ~= 'string' or location.ContainingTypeFullName == '' then
    return nil
  end
  return M.for_type(assembly, location.ContainingTypeFullName)
end

function M.is(name)
  return type(name) == 'string' and name:sub(1, #PREFIX) == PREFIX
end

-- What a name stands for: { assembly = its path, type = the type's full name,
-- kind = M.Type.Decompiled or M.Type.DecompiledAssembly }, or nil when it is
-- not the name of decompiled code. A whole assembly has no type.
function M.parse(name)
  if not M.is(name) then
    return nil
  end
  local path, tail = name:sub(#PREFIX + 1):match('^(.+)/([^/]+)%.cs$')
  if not path then
    return nil
  end
  local assembly = decode(path):gsub('/', '\\')
  if tail == ASSEMBLY_TAIL then
    return { assembly = assembly, kind = M.Type.DecompiledAssembly }
  end
  return { assembly = assembly, type = decode(tail), kind = M.Type.Decompiled }
end

-- What is shown for a name where the whole of it is too long: the type, or the
-- assembly's file.
function M.short(name)
  local parsed = M.parse(name)
  if not parsed then
    return name
  end
  if parsed.kind == M.Type.DecompiledAssembly then
    return parsed.assembly:match('[^\\]+$') or parsed.assembly
  end
  return parsed.type .. '.cs'
end

return M
