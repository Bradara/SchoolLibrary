# Kate support for SchoolLibrary Markdown

Tools for writing SchoolLibrary documents locally in [Kate](https://kate-editor.org/).

## Syntax highlighting

`schoollibrary-markdown.xml` is Kate's Markdown definition extended with the formatting that
SchoolLibrary renders:

| Element | Example |
|---|---|
| Inline and display math (KaTeX, mhchem) | `$\frac{1}{2}$`, `$$x^2$$`, `$\ce{H2O}$` |
| Function graphs | ```` ```graph ```` |
| Geometry drawings | ```` ```geometry ```` |
| Diagrams | ```` ```mermaid ```` |
| PowerShell code | ```` ```powershell ````, ```` ```ps1 ```` |

Inside `graph` and `geometry` blocks, lines that SchoolLibrary would reject are marked as errors
(for example an unknown function, or a point named with a Cyrillic letter). In `mermaid` blocks,
unquoted Cyrillic labels of an `x-axis` are marked too, since `xychart-beta` needs them in quotes.

### Install

```bash
tools/kate/install.sh
```

The definition goes to `~/.local/share/org.kde.syntax-highlighting/syntax/`. Restart Kate. It has a
higher priority than the built-in Markdown, so `*.md` files use it automatically; it can also be
chosen in **Tools → Highlighting → Markup → SchoolLibrary Markdown**.

`sample.md` shows every element, including intentional errors at the end.

### Rebuild

The definition is generated from the upstream Markdown definition (KSyntaxHighlighting 6.33):

```bash
curl -L -o /tmp/markdown.xml \
  https://invent.kde.org/frameworks/syntax-highlighting/-/raw/v6.33.0/data/syntax/markdown.xml
python3 tools/kate/build-syntax.py /tmp/markdown.xml tools/kate/schoollibrary-markdown.xml
```

To check it without installing:

```bash
ksyntaxhighlighter6 -s "SchoolLibrary Markdown" -f ansi tools/kate/sample.md
```

(with `XDG_DATA_HOME` pointing to a folder that contains
`org.kde.syntax-highlighting/syntax/schoollibrary-markdown.xml`).

## License

The definition is based on Kate's Markdown definition by Darrin Yeager, Claes Holmerson and
Nibaldo González, licensed under GPL and BSD (later changes under MIT).
