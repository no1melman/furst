{ runCommand, vimUtils, tree-sitter-furst, src, version }:

vimUtils.toVimPlugin (runCommand "furst-nvim-${version}" { } ''
  mkdir -p $out/parser
  cp -r ${src}/nvim/. $out/
  cp ${tree-sitter-furst}/parser $out/parser/furst.so
  cp -r ${src}/tree-sitter-furst/queries $out/
'')
