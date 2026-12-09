# Step 4: generic types in annotations (EPICS 8.1 + 8.5)

One topic at a time. Decided items move to the bottom with the answer.

## Open

## Decided
- [x] 1. `TFun` shape: keeps the param list until Epic 13; `TCon` + curried `TApp` added (ADR-0010.2p)
- [x] 2. Primitives `TCon "<keyword>"`, structs `TCon "<qualified name>"`; named values (`tI32`) to build, literal patterns to match; `toTypeDefinition` errors on `TApp` until 8.8; `inferTypeName` prints `Result<E, i32>`
- [x] 3. `TypeDefinitions` gains `TypeParam of string` (lexer, by name) and `Applied of head: TypeDefinitions * args: TypeDefinitions list`; permanent. `.fso` writer ICE on them (permanent); `.fsi` error until 8.10
- [x] 4. Recursive `typeChoicesTokenParser`: `name [<type, ...>]`, `<` glued to name, spaces optional inside; names classified primitive / `TypeParam` / `UserDefined`; `_` is a hole → `Inferred` (ADR-0010.3p); `List<>` errors with hint
- [x] 5. Type params parse; checker rejects "generic functions aren't supported yet (EPICS 8.3–8.4)"; `struct T`/`struct TKey` is an error now (ADR-0010.1p rule 4)
- [x] 7. `let f<T, U>` and `struct Pair<A, B>` parse now, checker rejects (8.3–8.4 / 8.7); list takes only param-shaped names, no duplicates. 8.1 + 8.5 tickable at end of step 4
- [x] 6. Tests: 8.1 = existing suite unchanged; lexer/parser tree + error tests; resolver recurses into `Applied` (head first); checker rejects `TypeParam`, holes infer. No integration test until step 5. Arity table (8.2) deferred to step 5
