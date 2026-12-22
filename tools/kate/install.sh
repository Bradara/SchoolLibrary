#!/usr/bin/env bash
# Installs the Kate support for SchoolLibrary Markdown for the current user:
#   - the syntax definition and the snippets,
#   - the preview program (sl-md-preview, needs the .NET SDK) and the Kate external tool that runs it,
#   - the side panel plugin, when cmake and the KDE development packages are installed.
# Run it again after pulling changes. "--no-preview" installs only the first two.
set -euo pipefail

here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
repo="$(cd "$here/../.." && pwd)"
data="${XDG_DATA_HOME:-$HOME/.local/share}"
config="${XDG_CONFIG_HOME:-$HOME/.config}"

mkdir -p "$data/org.kde.syntax-highlighting/syntax" "$data/ktexteditor_snippets/data"
cp "$here/schoollibrary-markdown.xml" "$data/org.kde.syntax-highlighting/syntax/"
cp "$here/schoollibrary-snippets.xml" "$data/ktexteditor_snippets/data/"
echo "Installed the syntax definition and the snippets."

if [[ "${1:-}" != "--no-preview" ]]; then
    app="$data/schoollibrary/md-preview"
    bin="$HOME/.local/bin"

    # A running preview server would keep serving the old files
    pkill -f "sl-md-preview --serve" 2>/dev/null || true

    rm -rf "$app"
    dotnet publish "$repo/tools/SchoolLibrary.MdPreview/SchoolLibrary.MdPreview.csproj" -c Release -o "$app" --nologo -v quiet
    mkdir -p "$bin"
    ln -sf "$app/sl-md-preview" "$bin/sl-md-preview"
    echo "Installed the preview: $bin/sl-md-preview"

    mkdir -p "$config/kate/externaltools"
    sed "s|@EXECUTABLE@|$bin/sl-md-preview|" "$here/schoollibrary-preview.ini" \
        > "$config/kate/externaltools/schoollibrary-preview.ini"
    echo "Installed the Kate external tool \"Преглед в SchoolLibrary\"."

    # The side panel (a C++ plugin). It needs: cmake extra-cmake-modules kf6-ktexteditor-devel qt6-qtwebengine-devel
    if command -v cmake >/dev/null 2>&1; then
        build="${XDG_CACHE_HOME:-$HOME/.cache}/schoollibrary/kate-plugin-build"
        plugins="$HOME/.local/lib64/qt6/plugins"
        cmake -S "$repo/tools/kate-plugin" -B "$build" -DCMAKE_BUILD_TYPE=Release -Wno-dev >/dev/null
        cmake --build "$build" -j"$(nproc)"
        mkdir -p "$plugins/kf6/ktexteditor"
        cp "$build/bin/kf6/ktexteditor/slpreviewplugin.so" "$plugins/kf6/ktexteditor/" 2>/dev/null \
            || cp "$(find "$build" -name slpreviewplugin.so | head -n 1)" "$plugins/kf6/ktexteditor/"
        echo "Installed the Kate plugin: $plugins/kf6/ktexteditor/slpreviewplugin.so"

        # Kate finds plugins in user folders only through QT_PLUGIN_PATH, set for the whole Plasma session
        env_dir="$config/plasma-workspace/env"
        mkdir -p "$env_dir"
        cat > "$env_dir/schoollibrary.sh" <<'EOF'
export QT_PLUGIN_PATH="$HOME/.local/lib64/qt6/plugins${QT_PLUGIN_PATH:+:$QT_PLUGIN_PATH}"
EOF
        case ":${QT_PLUGIN_PATH:-}:" in
            *":$plugins:"*) ;;
            *) echo "Log out and back in once (or start Kate with: QT_PLUGIN_PATH=$plugins kate)." ;;
        esac
        echo "Then enable \"Преглед в SchoolLibrary\" in Kate: Settings → Configure Kate → Plugins."
    else
        echo "Skipped the Kate plugin (no cmake). Packages: cmake extra-cmake-modules kf6-ktexteditor-devel qt6-qtwebengine-devel"
    fi
fi

echo "Restart Kate. The first time, enable the \"SchoolLibrary\" repository in the Snippets tool view."
