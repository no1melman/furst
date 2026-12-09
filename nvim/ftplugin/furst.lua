vim.bo.shiftwidth = 2
vim.bo.tabstop = 2
vim.bo.softtabstop = 2
vim.bo.expandtab = true
vim.bo.commentstring = "// %s"
vim.bo.indentexpr = "v:lua.require'furst.indent'.get()"
vim.bo.indentkeys = "0},!^F,o,O"

pcall(vim.treesitter.start)

vim.b.undo_ftplugin = "setlocal shiftwidth< tabstop< softtabstop< expandtab< indentexpr< indentkeys< commentstring<"
