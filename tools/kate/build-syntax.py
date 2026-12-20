"""Builds schoollibrary-markdown.xml from Kate's markdown.xml.

Usage: python3 build-syntax.py <markdown.xml> schoollibrary-markdown.xml
markdown.xml: https://invent.kde.org/frameworks/syntax-highlighting/-/raw/v6.33.0/data/syntax/markdown.xml
"""
import sys

src, dst = sys.argv[1], sys.argv[2]
xml = open(src, encoding="utf-8").read()


def replace_once(old, new):
    global xml
    count = xml.count(old)
    if count != 1:
        sys.exit(f"expected one match, found {count}: {old[:80]!r}")
    xml = xml.replace(old, new)


NOTE = """<!--
    SchoolLibrary Markdown: Kate's Markdown definition (version 33, KSyntaxHighlighting 6.33)
    extended with the formatting that SchoolLibrary renders:
      - math: $inline$ and $$display$$ (KaTeX, mhchem \\ce{...})
      - ```graph     function graphs (GraphSpec)
      - ```geometry  geometry drawings (GeometrySpec)
      - ```mermaid   diagrams
      - ```powershell / ```ps1 code
    Lines that SchoolLibrary would reject inside graph/geometry blocks are marked as errors.
-->
"""
replace_once("<!DOCTYPE language", NOTE + "<!DOCTYPE language")

# Entities shared by the new rules
replace_once('<!ENTITY checkbox', """<!ENTITY ptname "[A-Z](?:_?[0-9]{1,2})?'{0,2}">
<!ENTITY number "[\\-−]?\\d+(?:[\\.,]\\d+)?">
<!ENTITY checkbox""")

replace_once(
    '<language name="Markdown" version="33" kateversion="6.22" section="Markup" '
    'extensions="*.md;*.mmd;*.markdown;*.md.html" mimetype="text/markdown" priority="15" '
    'author="Darrin Yeager, Claes Holmerson" license="GPL,BSD">',
    '<language name="SchoolLibrary Markdown" version="1" kateversion="6.22" section="Markup" '
    'extensions="*.md;*.markdown" mimetype="text/markdown" priority="16" '
    'author="Darrin Yeager, Claes Holmerson, SchoolLibrary" license="GPL,BSD">')

# Math before emphasis, so that "_" and "*" inside a formula are not taken as italic/bold
FIND_MATH = '        <IncludeRules context="find-math"/>\n'
replace_once("        <!-- Find Strong, Emphasis and Strikethrough Text -->\n        <DetectChar context=\"find-strong-normal\"",
             FIND_MATH + "        <!-- Find Strong, Emphasis and Strikethrough Text -->\n        <DetectChar context=\"find-strong-normal\"")
replace_once("""        <!-- Strong, emphasis, strong-emphasis and strikethrough text -->
        <AnyChar context="find-strong-emphasis-blockquote\"""",
             FIND_MATH + """        <!-- Strong, emphasis, strong-emphasis and strikethrough text -->
        <AnyChar context="find-strong-emphasis-blockquote\"""")
replace_once("""        <!-- Strong, emphasis, strong-emphasis and strikethrough text -->
        <AnyChar context="find-strong-emphasis-list\"""",
             FIND_MATH + """        <!-- Strong, emphasis, strong-emphasis and strikethrough text -->
        <AnyChar context="find-strong-emphasis-list\"""")
# ...and in the common rules (tables, headers' neighbours), right after inline code
replace_once("""        <!-- Find Fenced Code Block -->
        <RegExpr attribute="Fenced Code" context="find-lang-fenced-code\"""",
             FIND_MATH + """        <!-- Find Fenced Code Block -->
        <RegExpr attribute="Fenced Code" context="find-lang-fenced-code\"""")

# Fenced blocks of SchoolLibrary (the site matches these names exactly, so they are case-sensitive)
replace_once("""        <RegExpr attribute="Fenced Code" context="#pop!bash-code\"""",
             """        <RegExpr attribute="Fenced Code" context="#pop!graph-code" String="&fcode;\\s*graph&end;" beginRegion="code-block"/>
        <RegExpr attribute="Fenced Code" context="#pop!geometry-code" String="&fcode;\\s*geometry&end;" beginRegion="code-block"/>
        <RegExpr attribute="Fenced Code" context="#pop!mermaid-code" String="&fcode;\\s*mermaid&end;" beginRegion="code-block"/>
        <RegExpr attribute="Fenced Code" context="#pop!powershell-code" String="&fcode;\\s*(?:powershell|ps1)&end;" beginRegion="code-block"/>
        <RegExpr attribute="Fenced Code" context="#pop!bash-code\"""")

CONTEXTS = r"""
      <!-- ===== SchoolLibrary: math ===== -->
      <context name="find-math" attribute="Normal Text" lineEndContext="#stay">
        <Detect2Chars attribute="Backslash Escape" char="\" char1="$"/>
        <StringDetect attribute="Math Delimiter" context="math-display" String="$$" beginRegion="math"/>
        <!-- $x$: no space after the opening and before the closing dollar, no digit after it (as in Markdig) -->
        <RegExpr attribute="Math Delimiter" context="math-inline" String="\$(?=(?:[^\s$\\]|\\.)(?:(?:\\.|[^$\\])*(?:[^\s$\\]|\\.))?\$(?!\d))"/>
      </context>
      <context name="math-display" attribute="Math" lineEndContext="#stay">
        <StringDetect attribute="Math Delimiter" context="#pop" String="$$" endRegion="math"/>
        <IncludeRules context="math-common"/>
      </context>
      <context name="math-inline" attribute="Math" lineEndContext="#pop">
        <DetectChar attribute="Math Delimiter" context="#pop" char="$"/>
        <IncludeRules context="math-common"/>
      </context>
      <context name="math-common" attribute="Math" lineEndContext="#stay">
        <RegExpr attribute="Math Command" String="\\(?:[A-Za-z]+|.)"/>
        <AnyChar attribute="Math Brace" String="{}"/>
        <AnyChar attribute="Math Operator" String="_^&amp;=+-*/&lt;&gt;|"/>
        <RegExpr attribute="Math Number" String="\d+(?:[\.,]\d+)?"/>
      </context>

      <!-- ===== SchoolLibrary: ```graph ===== -->
      <context name="graph-code" attribute="Graph" lineEndContext="#stay">
        <IncludeRules context="code"/>
        <RegExpr attribute="Comment" String="#.*$" firstNonSpace="true"/>
        <RegExpr attribute="Graph Keyword" context="sl-title" String="(?:заглавие|title)\s*:" firstNonSpace="true" insensitive="true"/>
        <RegExpr attribute="Graph Keyword" context="graph-point" String="(?:точка|point)\s*:" firstNonSpace="true" insensitive="true"/>
        <RegExpr attribute="Graph Keyword" context="graph-expr" String="[xy]\s*:" firstNonSpace="true" insensitive="true"/>
        <RegExpr attribute="Graph Name" context="graph-expr" String="(?:y|[a-zA-Z][a-zA-Z0-9_]{0,9}\s*\(\s*x\s*\))\s*=" firstNonSpace="true"/>
        <RegExpr attribute="Graph Name" context="graph-expr" String="x\s*=(?=[^xX=]+$)" firstNonSpace="true"/>
        <RegExpr attribute="Error" String="\S.*$" firstNonSpace="true"/>
      </context>
      <context name="graph-point" attribute="Graph" lineEndContext="#pop">
        <RegExpr attribute="Label" String="(?&lt;=\))\s*[^()]+$"/>
        <IncludeRules context="graph-expr"/>
      </context>
      <context name="graph-expr" attribute="Graph" lineEndContext="#pop">
        <RegExpr attribute="Graph Function" String="arcsin|asin|arccos|acos|arctan|arctg|atan|sin|cos|tan|tg|cotg|cot|ctg|sqrt|abs|ln|log2|log|lg|exp|floor|ceil|round|sign|√"/>
        <RegExpr attribute="Graph Constant" String="pi|π|e"/>
        <DetectChar attribute="Graph Variable" char="x"/>
        <RegExpr attribute="Number" String="\d+(?:[\.,]\d+)?"/>
        <RegExpr attribute="Operator" String="\.\.\.?|…|[\-−+*/:^|²³;,()]"/>
        <RegExpr attribute="Error" String="[^\s\d\-−+*/:^|²³;,()\.…]+"/>
      </context>

      <!-- ===== SchoolLibrary: ```geometry ===== -->
      <context name="geometry-code" attribute="Graph" lineEndContext="#stay">
        <IncludeRules context="code"/>
        <RegExpr attribute="Comment" String="#.*$" firstNonSpace="true"/>
        <RegExpr attribute="Graph Keyword" context="geometry-point" String="(?:точка|point)\s*:\s*(?=&ptname;\s*=?\s*\()" firstNonSpace="true" insensitive="true"/>
        <RegExpr attribute="Point Name" context="geometry-coords" String="&ptname;(?=\s*=?\s*\()" firstNonSpace="true"/>
        <RegExpr attribute="Graph Keyword" context="sl-title" String="(?:заглавие|title)\s*:" firstNonSpace="true" insensitive="true"/>
        <RegExpr attribute="Graph Keyword" context="geometry-bool" String="(?:оси|axes)\s*:" firstNonSpace="true" insensitive="true"/>
        <RegExpr attribute="Graph Keyword" context="geometry-circle" String="(?:окръжност|circle)\s*:" firstNonSpace="true" insensitive="true"/>
        <RegExpr attribute="Graph Keyword" context="geometry-figure" String="(?:отсечка|segment|права|line|лъч|ray|триъгълник|triangle|четириъгълник|quadrilateral|многоъгълник|polygon|ъгъл|angle)\s*:" firstNonSpace="true" insensitive="true"/>
        <RegExpr attribute="Error" String="\S.*$" firstNonSpace="true"/>
      </context>
      <context name="geometry-point" attribute="Graph" lineEndContext="#pop">
        <RegExpr attribute="Point Name" context="#pop!geometry-coords" String="&ptname;"/>
      </context>
      <context name="geometry-coords" attribute="Graph" lineEndContext="#pop">
        <RegExpr attribute="Number" String="&number;"/>
        <AnyChar attribute="Operator" String="=();,"/>
        <RegExpr attribute="Error" String="[^\s=();,]+"/>
      </context>
      <!-- The first point is required (a Cyrillic "АВС" is an error, not a label) -->
      <context name="geometry-figure" attribute="Graph" lineEndContext="#pop">
        <RegExpr attribute="Graph" String="\s+"/>
        <RegExpr attribute="Point Name" context="#pop!geometry-figure-rest" String="&ptname;(?=[\s,]|&ptname;|$)"/>
        <RegExpr attribute="Error" String="\S.*$"/>
      </context>
      <context name="geometry-figure-rest" attribute="Graph" lineEndContext="#pop">
        <RegExpr attribute="Point Name" String="&ptname;(?=[\s,]|&ptname;|$)"/>
        <RegExpr attribute="Graph" String="[\s,]+(?=&ptname;(?:[\s,]|&ptname;|$))"/>
        <RegExpr attribute="Label" String="\s+\S.*$"/>
        <RegExpr attribute="Error" String="\S+"/>
      </context>
      <context name="geometry-circle" attribute="Graph" lineEndContext="#pop">
        <RegExpr attribute="Point Name" String="&ptname;(?=\s|$)"/>
        <RegExpr attribute="Number" String="&number;(?=\s|$)"/>
        <RegExpr attribute="Error" String="\S+"/>
      </context>
      <context name="geometry-bool" attribute="Graph" lineEndContext="#pop">
        <RegExpr attribute="Graph Constant" String="\s*(?:да|не|yes|no|true|false)\s*$" insensitive="true"/>
        <RegExpr attribute="Error" String="\S.*$"/>
      </context>
      <context name="sl-title" attribute="Label" lineEndContext="#pop"/>

      <!-- ===== SchoolLibrary: ```mermaid ===== -->
      <context name="mermaid-code" attribute="Graph" lineEndContext="#stay">
        <IncludeRules context="code"/>
        <RegExpr attribute="Comment" String="%%.*$" firstNonSpace="true"/>
        <!-- In xychart-beta, Cyrillic labels of the x axis work only in quotes -->
        <RegExpr attribute="Graph Keyword" context="mermaid-axis" String="[xy]-axis\b" firstNonSpace="true"/>
        <RegExpr attribute="Graph Keyword" String="(?:flowchart|graph|sequenceDiagram|classDiagram|stateDiagram(?:-v2)?|erDiagram|gantt|pie|journey|gitGraph|mindmap|timeline|quadrantChart|xychart-beta|sankey-beta|block-beta)\b" firstNonSpace="true"/>
        <RegExpr attribute="Graph Function" String="\b(?:TD|TB|BT|RL|LR)\b"/>
        <RegExpr attribute="Graph Function" String="\b(?:subgraph|end|title|section|participant|actor|loop|alt|else|opt|par|and|critical|break|rect|note|over|left of|right of|activate|deactivate|autonumber|bar|line|showData|class|classDef|style|linkStyle|direction|dateFormat|axisFormat)\b"/>
        <IncludeRules context="mermaid-common"/>
      </context>
      <context name="mermaid-axis" attribute="Graph" lineEndContext="#pop">
        <IncludeRules context="mermaid-common"/>
        <RegExpr attribute="Error" String="[\p{Cyrillic}]+"/>
      </context>
      <context name="mermaid-common" attribute="Graph" lineEndContext="#stay">
        <RegExpr attribute="String" String="&quot;[^&quot;]*&quot;"/>
        <RegExpr attribute="String" String="\|[^|]*\|"/>
        <RegExpr attribute="Operator" String="&lt;?(?:-{2,}|={2,}|-\.+-?)(?:&gt;{1,2}|[xo])?|-&gt;&gt;?|--[x)]|:::?"/>
        <AnyChar attribute="Operator" String="[](){}&gt;:"/>
        <RegExpr attribute="Number" String="\b\d+(?:\.\d+)?\b"/>
      </context>

      <context name="powershell-code" attribute="Normal Text" lineEndContext="#stay">
        <IncludeRules context="code"/>
        <IncludeRules context="##PowerShell" includeAttrib="true"/>
      </context>
"""
replace_once('      <context name="inc" attribute="Normal Text" lineEndContext="#stay">',
             CONTEXTS.lstrip("\n") + '      <context name="inc" attribute="Normal Text" lineEndContext="#stay">')

ITEMS = """      <itemData name="Math" defStyleNum="dsSpecialString" spellChecking="false"/>
      <itemData name="Math Delimiter" defStyleNum="dsKeyword" spellChecking="false"/>
      <itemData name="Math Command" defStyleNum="dsFunction" spellChecking="false"/>
      <itemData name="Math Brace" defStyleNum="dsOperator" spellChecking="false"/>
      <itemData name="Math Operator" defStyleNum="dsOperator" spellChecking="false"/>
      <itemData name="Math Number" defStyleNum="dsDecVal" spellChecking="false"/>
      <itemData name="Graph" defStyleNum="dsNormal" spellChecking="false"/>
      <itemData name="Graph Keyword" defStyleNum="dsKeyword" spellChecking="false"/>
      <itemData name="Graph Name" defStyleNum="dsVariable" spellChecking="false"/>
      <itemData name="Graph Function" defStyleNum="dsFunction" spellChecking="false"/>
      <itemData name="Graph Constant" defStyleNum="dsConstant" spellChecking="false"/>
      <itemData name="Graph Variable" defStyleNum="dsVariable" spellChecking="false"/>
      <itemData name="Point Name" defStyleNum="dsDataType" bold="true" spellChecking="false"/>
      <itemData name="Label" defStyleNum="dsString"/>
      <itemData name="String" defStyleNum="dsString"/>
      <itemData name="Number" defStyleNum="dsDecVal" spellChecking="false"/>
      <itemData name="Operator" defStyleNum="dsOperator" spellChecking="false"/>
      <itemData name="Error" defStyleNum="dsError" spellChecking="false"/>
"""
replace_once('      <itemData name="Normal Text" defStyleNum="dsNormal"/>\n',
             '      <itemData name="Normal Text" defStyleNum="dsNormal"/>\n' + ITEMS)

open(dst, "w", encoding="utf-8").write(xml)
print("ok", dst)
