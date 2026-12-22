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

This installs the syntax definition (to `~/.local/share/org.kde.syntax-highlighting/syntax/`),
the snippets (to `~/.local/share/ktexteditor_snippets/data/`) and the preview (see below). Restart Kate. It has a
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

## Snippets

`schoollibrary-snippets.xml` holds the same templates as the toolbar and dialogs of the site's
Markdown editor. Type the start of a name and press **Ctrl+Space** (or pick one in the Snippets tool
view). **Tab** moves to the next field, **Esc** finishes. Selected text goes into the first field,
for example select `a+b` and insert `frac` to get `\frac{a+b}{b}`.

| Group | Names |
|---|---|
| Text | `bold`, `italic`, `link`, `image`, `table` |
| Formula | `math` (`$…$`), `mathblock` (`$$…$$`) |
| Inside a formula | `frac`, `pow`, `sub`, `sqrt`, `root`, `paren`, `abs`, `segment`, `vec`, `text`, `log`, `sum`, `int`, `lim`, `cases`, `matrix` |
| Chemistry | `ce`, `reaction`, `reversible`, `ion` |
| Graph | `graph`, `graph2` |
| Geometry | `geo-triangle`, `geo-circle`, `geo-quadrilateral`, `geo-axes` |
| Diagrams | `flowchart`, `pie`, `bar`, `linechart`, `timeline`, `mindmap`, `sequence` |
| Code | `code-cs`, `code-py`, `code-java`, `code-js`, `code-cpp`, `code-sql`, `code-html`, `code-css`, `code` |

The first time, enable the **SchoolLibrary** repository with its checkbox in the Snippets tool view
(**Settings → Tool Views → Show Snippets**; the Snippets plugin must be enabled in **Settings →
Configure Kate → Plugins**). A keyboard shortcut can be set for any snippet there.

Note for editing the file: a field `${name=default}` ends at the first `}`, so a default value
cannot contain one (write `\u007d` inside the JavaScript string instead).

## Preview

`sl-md-preview` shows a document in the browser exactly as SchoolLibrary renders it: the same Markdown
renderer and sanitizer (the `SchoolLibrary.Services` project), the site's CSS, KaTeX and Mermaid, the
four themes. The page refreshes whenever the file is saved and keeps its place on the screen.
Above the document it lists what to fix before uploading: formulas, diagrams, graphs and drawings
with errors, missing pictures, pictures that are only on this computer (upload them with the
**Picture** button of the site's editor), a text over the site's limit.

In Kate: **Tools → External Tools → SchoolLibrary → Преглед в SchoolLibrary** (it saves the document
first). A keyboard shortcut can be set in **Settings → Configure Keyboard Shortcuts**. Turning on
**Settings → Configure Kate → Open/Save → Auto save** refreshes the preview while you type.

From a terminal:

```bash
sl-md-preview lesson.md [--port 5190] [--site https://pmglibrary.duckdns.org] [--no-browser]
```

How it works: the command starts a small server on `127.0.0.1:5190` in the background (it stops
after 30 minutes without an open preview page; its log is `~/.cache/sl-md-preview.log`), opens the
document in it and the browser on it. The server:

- answers only to `localhost`/`127.0.0.1` in the `Host` header (no DNS rebinding) and opens a document
  only on a request with the `X-SL-Preview` header (a web page cannot send it without a preflight);
- reads only opened `.md`/`.markdown` files and pictures in their folders (png, jpg, gif, webp, svg);
  relative links to other Markdown files next to the document open them in the preview;
- fetches pictures uploaded to the site (`/Resources/Image/{id}`) from `--site`, and sends other site
  addresses (`/Resources/...`) to the site.

`install.sh` publishes it to `~/.local/share/schoollibrary/md-preview`, links
`~/.local/bin/sl-md-preview` and adds the external tool to `~/.config/kate/externaltools/`; it needs
the .NET SDK. `install.sh --no-preview` installs only the syntax definition and the snippets.

### Side panel in Kate

`tools/kate-plugin` is a Kate plugin that shows the same preview in a panel on the right, next to the
text, and refreshes it while you type (without saving): it sends the unsaved text to the preview
server (`POST /doc/{id}/_draft`), which shows it until the file is saved or closed. Links open in the
usual browser. The panel follows the active document.

Build packages (Fedora):

```bash
sudo dnf install cmake extra-cmake-modules kf6-ktexteditor-devel qt6-qtwebengine-devel
```

`install.sh` builds it when `cmake` is present, puts it in `~/.local/lib64/qt6/plugins/kf6/ktexteditor/`
and adds `~/.config/plasma-workspace/env/schoollibrary.sh`, which sets `QT_PLUGIN_PATH` for the Plasma
session (Kate looks for plugins in user folders only through it). After the first install log out and
back in, then enable **Преглед в SchoolLibrary** in **Settings → Configure Kate → Plugins**; the panel
is **Преглед SchoolLibrary** on the right edge.

## License

The definition is based on Kate's Markdown definition by Darrin Yeager, Claes Holmerson and
Nibaldo González, licensed under GPL and BSD (later changes under MIT).
