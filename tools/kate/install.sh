#!/usr/bin/env bash
# Installs the SchoolLibrary Markdown syntax definition for Kate (and other KDE editors) of the current user.
set -euo pipefail

here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
target="${XDG_DATA_HOME:-$HOME/.local/share}/org.kde.syntax-highlighting/syntax"

mkdir -p "$target"
cp "$here/schoollibrary-markdown.xml" "$target/"
echo "Installed to $target/schoollibrary-markdown.xml"
echo "Restart Kate. Markdown files (*.md) now open as \"SchoolLibrary Markdown\"."
