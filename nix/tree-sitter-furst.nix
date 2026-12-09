{ tree-sitter, src, version }:

tree-sitter.buildGrammar {
  language = "furst";
  inherit version;
  src = "${src}/tree-sitter-furst";
  generate = true;
}
