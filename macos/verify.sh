#!/bin/bash
# Verify the installed application with the Mac's native CPU, without Xcode.
set -euo pipefail
app="$HOME/Library/Input Methods/EEVEE.app"
exe="$app/Contents/MacOS/EEVEE"
if [[ "$(uname -s)" != Darwin || ! -x "$exe" ]]; then
    echo "请先在 Mac 上安装 EEVEE，再运行本检查。" >&2
    exit 1
fi
/usr/bin/codesign --verify --strict --all-architectures "$app"
cpu=x86_64
if [[ "$(sysctl -in hw.optional.arm64 || true)" == 1 ]]; then cpu=arm64; fi
echo "正在检查已安装的 EEVEE，使用 $cpu 原生架构。"
/usr/bin/arch "-$cpu" "$exe" --self-test
/usr/bin/arch "-$cpu" "$exe" --check-input-source
if [[ -t 0 && -t 1 && -z "${CI:-}" ]]; then
    echo "请从输入法菜单切换到 EEVEE，按 nihao 和空格，再按回车。"
    IFS= read -r sample
    /usr/bin/arch "-$cpu" "$exe" --check-selected
    if [[ "$sample" != 你好 ]]; then
        echo "未收到预期的「你好」，请确认已关闭英文直通，重新登录后再试。" >&2
        exit 1
    fi
    echo "已确认系统选中 EEVEE，终端收到「你好」。"
fi
