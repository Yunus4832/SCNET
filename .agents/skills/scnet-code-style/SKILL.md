---
name: scnet-code-style
description: "Apply SCNET C# style and MSBuild project-file layout when editing or reviewing C#, csproj, props, targets, esproj or slnx files. Covers XML documentation comments, global imports, project ownership, XML grouping, paths and focused style validation."
---

# SCNET Code Style

Treat the repository `.editorconfig` as the source of truth for mechanically expressible style. A successful build does not prove code-style compliance because SCNET does not yet enforce every IDE diagnostic during compilation.

## C# 文档注释

XML 文档注释用中文。保留代码标识符、协议和格式名称、字面量及 XML 引用的原写法。新增 C# 文件时，用一句 `/// <summary>` 说明主要类型的职责。分文件类型的总说明放在主声明处；只有程序集属性或全局导入的文件无需添加文件头注释。

类和方法通常只需一句简短说明。当名称、签名和惯例已充分表达用途时，可以省略，例如直接转发的字典查询或常规相等性比较。接口或基类统一说明共有契约，实现需要显式引用时用 `<inheritdoc/>`。私有方法也按阅读价值取舍。

**只记录调用方需要依赖的信息。** 优先说明所有权、线程约束、单位、调用顺序、失败后的状态，以及容易被误解的返回值。方法、构造函数和主构造函数的形参见名知意时省略 `<param>`；主构造函数确有特殊参数约束时，把标签写在类型声明上。`<returns>`、`<exception>` 和 `<remarks>` 按需使用。例如，“时间预算在区块之间检查”值得写；把 `chunk` 解释成“区块”可以省略。

**按契约变化维护注释。** 修改签名、行为或资源生命周期时，在同一改动中核对相邻文档和继承的接口说明。易变的阈值、当前算法步骤和版本沿革通常留在实现、测试或变更记录中。只有数值本身属于协议、文件格式或调用约定时才写入文档。发现过时说明应按现行实现修正；行为已经移除或名称已经足够清楚时直接删除。评审以误用风险和维护价值为准，无需追求注释覆盖率。

普通单行和行末注释用于解释实现理由、单位或必须维持的条件。删除已弃用的注释代码、失效的版本标记和逐行复述，保留仍有依据的设计原因。

## 日志消息

程序诊断日志（`Log.*` 与 `ILogger`）统一使用简明英文，避免输出中文或其他可能在无对应字体的终端/容器中显示为方框的非 ASCII 字符。

- **按严重度适度记录**：避免在每帧、每包等热路径打印高噪音调试日志，也不在防御性早退分支留下无信息量的 `Information` 噪声。
- **区分诊断日志与本地化文本**：面向用户的界面文案、交互式控制台提示与命令返回值仍走语言目录本地化，不与程序诊断日志混为一谈。

## Formatter responsibilities

`.editorconfig` separates basic EditorConfig options, Microsoft/Roslyn C# rules, and JetBrains
`resharper_` formatting extensions. Rider, ReSharper and CleanupCode understand the latter;
`dotnet format` ignores them. JetBrains is the canonical layout formatter; Roslyn is used for
syntax/naming style diagnostics, not as a second whitespace formatter. Their layout defaults differ
for constructs such as LINQ, initializers and anonymous methods; do not alternate them or claim
a Roslyn check validates all formatting preferences.

For field/property spacing and declaration wrapping, use a JetBrains formatter. Keep short signatures
compact; long or already multiline ordinary/primary constructor and record parameter lists use
one parameter per line, with the closing parenthesis on its own line. Apply the configured rules
rather than manually calculating platform- or editor-specific layouts. Long method/constructor calls
also use one argument per line, including target-typed `new(...)`, with the closing parenthesis
on its own line; short calls remain compact. Long binary-expression chains are chopped one operand
per line, with the operator at the end of the preceding line; in boolean chains this keeps
each `&&` / `||` condition separate. Short expressions remain compact. Method expression bodies (`=>`) are reserved for methods that
fit on one line including the declaration; expand longer ones to ordinary block bodies. Roslyn
`when_on_single_line` checks expression layout, not total declaration width, so it is not enabled
as an enforcement rule; review that width explicitly; do not mistake this for a lambda rule or merely move the expression below the arrow.

Rider MCP `reformat_file` can be tried, but verify actual output: returning `ok` alone does not prove
that C# formatting has completed. Changes may appear after the response; wait for files to settle
before inspecting or starting another formatter. If expected changes still do not appear, use CleanupCode. File mode
(`jb cleanupcode File1.cs File2.cs`) performs formatting only without loading the solution. If using
solution mode, explicitly select `--profile="Built-in: Reformat Code"`; the default Full Cleanup
can make unrelated syntax changes. Keep formatting separate from semantic/code-style fixes such
as primary-constructor conversion, and review those fixes independently.

For bulk formatting, save the pre-format working tree (including user edits) under `.agent-work/`,
exclude generated files and dependency copies, inspect representative output before expanding,
and verify that formatting does not change code tokens, literal values or preprocessor directives.
Compare against that saved baseline, not just HEAD when earlier edits are pending. Check stability
with a second formatting pass; inspect conflicts between formatters instead of alternating them.

## Project files

When editing or reviewing `.csproj`, `.props`, `.targets`, `.esproj` or `.slnx`, read
[project file style](references/project-files.md). It defines grouping, spacing, path conventions
and the semantic checks needed when reorganizing MSBuild XML. Start from the user's current diff
and preserve evaluation and build order while applying layout changes.

## Global imports

Keep SDK implicit imports enabled as configured by the project. Put custom project-wide imports and aliases in the project's root `GlobalUsings.cs`, not `<Using>` project items or a cross-layer shared props file. Keep narrow or platform-specific namespaces local to their source files. Do not repeat an existing global import locally. Shared Android launcher sources include the same global-import file in all ABI projects; do not create a parallel list per variant.

## Enum values

Enum members must declare explicit constant values, including the first/zero member. Keep existing
numeric values when adding initializers; preserve aliases, signed/unsigned ranges and intentional
Flags expressions. Do not renumber protocol or persisted enums as a style change. This is a syntax
rule, not a built-in `.editorconfig` formatting option.

The changed-file gate invokes the skill-owned .NET 10 file-based Roslyn checker
`scripts/check_explicit_enum_values.cs`; no analyzer dependency is added to product projects.
It checks conditional compilation branches as well. For a repository-wide check, run:

```bash
dotnet run --file .agents/skills/scnet-code-style/scripts/check_explicit_enum_values.cs -- --all
```

Run `bash .agents/skills/scnet-code-style/scripts/test_explicit_enum_values.sh` after changing
the checker to verify explicit values, Flags/aliases, integer boundaries, non-code text and inactive branches.

The checker reports `SCNETSTYLE001` through the command line. It does not install a live IDE diagnostic.
The first invocation restores its pinned Roslyn package; subsequent runs use the .NET/NuGet caches.

## Editing

- Read the root `.editorconfig` before editing C# or project files. Follow its brace, `var`, namespace, using, naming, encoding, line-ending, indentation, and final-newline rules while writing code; do not postpone obvious cleanup until validation.
- Preserve the style of surrounding code where `.editorconfig` is silent. Do not reformat unrelated legacy files or mix repository-wide cleanup into a functional change.
- Keep a file named after its primary top-level type. Small private implementation types may remain with their sole owner; split independently reusable or independently testable types into their own files.
- Place code in the narrowest project and directory that owns it. Shared contracts belong in the appropriate lower-level shared project, platform APIs stay in their platform project, and tests mirror the production subsystem they cover.
- Before introducing a project reference or moving a type, inspect nearby project references and the solution order. Do not create an upward dependency from infrastructure or protocol projects into game, UI, server, or platform layers.
- Prefer extending an established subsystem directory over creating generic `Helpers`, `Common`, or `Utils` dumping grounds. Name directories and namespaces for responsibility, not implementation technique.

## Validation

After any C# edit, run the repository helper from the repository root:

```bash
.agents/skills/scnet-code-style/scripts/validate_changed_csharp.sh
```

The helper checks explicit enum initializers, validates JetBrains formatting on temporary copies,
then verifies Roslyn syntax/naming style for changed files across the main and independent mod solutions. The formatting check leaves the working
tree untouched and preserves nested EditorConfig scopes. The JetBrains CLI is required for this gate but not ordinary builds. Install it as documented in
`Doc/BuildAndConfig.md`; set `SCNET_JB` when
its `jb` executable is not on PATH. A missing formatter is reported as a failed check, not silently
skipped. Do not run `dotnet format whitespace` as an additional gate against JetBrains-owned layout.
Run the narrowest affected build and tests separately under `scnet-change-validation`; compilation
is not a substitute for these checks.

If validation fails, fix the changed files rather than weakening `.editorconfig`, suppressing the diagnostic, or formatting unrelated files. Use a dedicated cleanup change when intentionally paying down existing repository-wide style debt.

For new or moved `.csproj` files, also inspect the focused diff to confirm target frameworks, platform properties, package references, and project references remain local to the intended project; the C# formatter does not validate project ownership.
