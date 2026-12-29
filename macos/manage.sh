#!/bin/bash
# Reversible application-only removal and rollback. Never invoke a backup,
# change keyboard preferences, terminate processes or delete user data.
set -euo pipefail
umask 077
if [[ $(uname -s) != Darwin || $EUID -eq 0 || "$HOME" != /* || "$HOME" == / ]]; then
    echo "请以当前 Mac 用户运行，无需 sudo。" >&2
    exit 1
fi

support="$HOME/Library/Application Support/EEVEE"
backups="$support/Backups"
inputs="$HOME/Library/Input Methods"
installed="$inputs/EEVEE.app"
for dir in "$HOME/Library" "$HOME/Library/Application Support" "$support" "$backups" "$inputs"; do
    if [[ -L "$dir" ]]; then
        echo "目录是符号链接，无法安全管理应用。" >&2
        exit 1
    fi
done

valid_app() {
    local path=$1
    [[ -d "$path" && ! -L "$path" && -x "$path/Contents/MacOS/EEVEE" &&
       ! -L "$path/Contents" && ! -L "$path/Contents/MacOS" && ! -L "$path/Contents/MacOS/EEVEE" &&
       ! -L "$path/Contents/Info.plist" &&
       $(/usr/bin/plutil -extract CFBundleIdentifier raw "$path/Contents/Info.plist") == com.epuir.inputmethod.EEVEE &&
       $(/usr/bin/plutil -extract CFBundleExecutable raw "$path/Contents/Info.plist") == EEVEE ]] &&
        /usr/bin/codesign --verify --strict --all-architectures "$path"
}
backup_name() {
    [[ "$1" =~ ^[0-9]{8}-[0-9]{6}\.[[:alnum:]]{8}$ ]]
}
usage() {
    echo "查看备份  bash manage.sh list"
    echo "移出输入法目录并备份  bash manage.sh remove --confirm"
    echo "恢复指定备份  bash manage.sh restore 备份编号 --confirm"
    echo "请先保存工作，关闭登录自启和运行中的任务，切到其他输入法，在系统设置中移除 EEVEE 后再操作。"
    echo "只从自己信任的备份恢复。不会删除设置、资料或钥匙串。"
}
if [[ $# == 1 && $1 == list ]]; then
    count=0
    for entry in "$backups"/*; do
        if [[ -d "$entry" && ! -L "$entry" ]] && backup_name "$(basename "$entry")" && valid_app "$entry/EEVEE.app"; then
            printf '%s    EEVEE %s\n' "$(basename "$entry")" "$(/usr/bin/plutil -extract CFBundleShortVersionString raw "$entry/EEVEE.app/Contents/Info.plist")"
            count=$((count+1))
        fi
    done
    if (( count == 0 )); then echo "没有可用的备份。"; fi
    exit 0
fi
restore=
if [[ $# == 3 && $1 == restore && $3 == --confirm ]] && backup_name "$2"; then
    restore="$backups/$2"
    if [[ -L "$restore" ]] || ! valid_app "$restore/EEVEE.app"; then
        echo "备份不存在或校验失败，未更改应用。" >&2
        exit 1
    fi
elif [[ $# != 2 || $1 != remove || $2 != --confirm ]]; then
    usage >&2
    exit 2
fi
if [[ -L "$installed" || -e "$installed" ]]; then
    if ! valid_app "$installed"; then
        echo "现有应用校验失败或同名路径被占用，未更改应用。" >&2
        exit 1
    fi
elif [[ -z "$restore" ]]; then
    echo "没有已安装的 EEVEE。"
    exit 0
fi
mkdir -p "$backups" "$inputs"
work=$(mktemp -d "$support/.recover.XXXXXXXX")
trap 'rm -rf "$work"' EXIT
if [[ -n "$restore" ]]; then
    /usr/bin/ditto "$restore/EEVEE.app" "$work/EEVEE.app"
    valid_app "$work/EEVEE.app"
fi
prior=
if [[ -d "$installed" ]]; then
    prior=$(mktemp -d "$backups/$(date +%Y%m%d-%H%M%S).XXXXXXXX")
    mv "$installed" "$prior/"
    echo "已移出应用并保留备份 $(basename "$prior")"
fi
if [[ -n "$restore" ]]; then
    if ! mv "$work/EEVEE.app" "$installed"; then
        if [[ -n "$prior" && ! -L "$installed" && ! -e "$installed" ]]; then
            mv "$prior/EEVEE.app" "$installed"
        fi
        exit 1
    fi
    echo "已恢复应用。请重新登录并在键盘设置中添加 EEVEE，再运行 bash verify.sh。"
else
    echo "已保留个人设置、钥匙串及资料。请退出登录后重新登录，以结束旧的输入法进程。"
fi
