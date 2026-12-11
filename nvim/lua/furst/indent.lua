-- Offside-rule indentation: indent after a line ending in `=` or `{`, outdent `}`.
local M = {}

function M.get()
  local lnum = vim.v.lnum
  local prev = vim.fn.prevnonblank(lnum - 1)
  while prev > 0 and vim.fn.getline(prev):match("^%s*//") do
    prev = vim.fn.prevnonblank(prev - 1)
  end
  if prev == 0 then
    return 0
  end

  local sw = vim.fn.shiftwidth()
  local indent = vim.fn.indent(prev)
  local prev_line = vim.fn.getline(prev)
  local line = vim.fn.getline(lnum)

  local opens = prev_line:match("[={]%s*$") ~= nil
  local closes = line:match("^%s*}") ~= nil

  if opens and closes then
    return indent
  elseif opens then
    return indent + sw
  elseif closes then
    return math.max(indent - sw, 0)
  end
  return indent
end

return M
