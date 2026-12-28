#!/bin/bash
# Install from an extracted package or after running bash macos/build.sh.
set -euo pipefail
cd "$(dirname "$0")"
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
echo "请保存工作，退出登录并重新登录。在「系统设置 → 键盘 → 文本输入 → 编辑」点 +，在「简体中文」下添加 EEVEE。"
