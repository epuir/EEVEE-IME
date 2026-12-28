#!/bin/bash
# Install from an extracted package or after running bash macos/build.sh.
set -euo pipefail
cd "$(dirname "$0")"
if (( $# > 1 )) || [[ $# -eq 1 && "${1:-}" != --no-activate ]]; then
    echo "用法：bash install.sh [--no-activate]" >&2
    exit 2
fi
if [[ $(uname -s) != Darwin || $EUID -eq 0 || -z "${HOME:-}" ]]; then
    echo "请用当前 Mac 用户安装，无需 sudo。" >&2
    exit 1
fi
os=$(sw_vers -productVersion)
if (( ${os%%.*} < 13 )); then
    echo "EEVEE 需要 macOS 13 或更新版本。" >&2
    exit 1
fi

source_app="$PWD/EEVEE.app"
if [[ ! -d "$source_app" && -f "$PWD/build.sh" ]]; then
    source_app="$PWD/../outputs/macos/EEVEE.app"
fi
destination="$HOME/Library/Input Methods/EEVEE.app"
support="$HOME/Library/Application Support/EEVEE"
is_eevee() {
    [[ ! -L "$1" && -x "$1/Contents/MacOS/EEVEE" &&
        $(plutil -extract CFBundleIdentifier raw "$1/Contents/Info.plist") == com.epuir.inputmethod.EEVEE ]]
}
if ! is_eevee "$source_app"; then
    echo "未找到完整的 EEVEE.app。请先解压完整的安装包，或在源码目录运行 bash macos/build.sh。" >&2
    exit 1
fi
if [[ -L "$destination" || -e "$destination" ]] && ! is_eevee "$destination"; then
    echo "目标位置已有其他文件，已停止安装。$destination" >&2
    exit 1
fi

# Stage outside Input Methods so macOS sees only the finished bundle.
mkdir -p "$HOME/Library/Input Methods" "$support"
work=$(mktemp -d "$support/.install.XXXXXXXX")
trap 'rm -rf "$work"' EXIT
ditto "$source_app" "$work/EEVEE.app"
codesign --verify --strict --all-architectures "$work/EEVEE.app"
backup=
if [[ -d "$destination" ]]; then
    mkdir -p "$support/Backups"
    backup=$(mktemp -d "$support/Backups/$(date +%Y%m%d-%H%M%S).XXXXXXXX")
    mv "$destination" "$backup/"
    echo "已备份原版至 $backup/EEVEE.app"
fi
if ! mv "$work/EEVEE.app" "$destination"; then
    if [[ -n "$backup" && ! -e "$destination" ]]; then
        mv "$backup/EEVEE.app" "$destination"
    fi
    exit 1
fi
echo "已安装到 $destination"
if [[ "${1:-}" == --no-activate ]]; then
    echo "已按要求跳过输入法注册和启用。"
    exit 0
fi

# Run only the verified, installed copy. The app checks its own location
# before requesting registration and never changes the selected keyboard.
status=0
installed="$destination/Contents/MacOS/EEVEE"
"$installed" --enable-input-source || status=$?
if (( status == 9 )) && [[ -t 0 && -t 1 && -z "${CI:-}" && -z "${GITHUB_ACTIONS:-}" ]]; then
    # Opening the pane does not authorize anything. Check from a new process
    # after the user has finished, without reinstalling or selecting a source.
    if read -r -p "现在打开键盘设置，手动添加 EEVEE？[y/N] " answer && [[ "$answer" == [yY] ]]; then
        if /usr/bin/open 'x-apple.systempreferences:com.apple.Keyboard-Settings.extension?InputSources' ||
           /usr/bin/open -b com.apple.systempreferences; then
            if read -r -p "添加完成后回到终端，按回车检查启用状态。" answer; then
                status=0
                "$installed" --check-input-source || status=$?
            fi
        else
            echo "请手动打开「系统设置 → 键盘 → 文字输入 → 编辑」。" >&2
        fi
    fi
fi
if (( status == 9 )); then
    echo "应用已安装，输入法仍待启用。可在添加后运行以下命令检查状态：" >&2
    echo '"$HOME/Library/Input Methods/EEVEE.app/Contents/MacOS/EEVEE" --check-input-source' >&2
elif (( status != 0 )); then
    echo "应用已安装，但无法完成输入法检查。若系统阻止启动，请核对应用来源或在本机从源码构建。" >&2
    exit "$status"
fi
