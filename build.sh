#!/usr/bin/env bash
# 重新构建修补版 BBDown (1.6.3 源码 + 扫码登录 crossDomain 换 Cookie 补丁)
# 用法: ./build.sh [输出目录]  默认输出到 ./out
set -euo pipefail
HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
OUT="${1:-$HERE/out}"
WORK="$(mktemp -d)"
trap 'rm -rf "$WORK"' EXIT

# 1. .NET 8 SDK（AOT 编译，官方发布版即为此方式）
if [ ! -x "$HOME/.dotnet/dotnet" ]; then
  curl -sL https://dot.net/v1/dotnet-install.sh -o "$WORK/dotnet-install.sh"
  bash "$WORK/dotnet-install.sh" --channel 8.0 --install-dir "$HOME/.dotnet"
fi
export PATH="$HOME/.dotnet:$PATH" DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1

# 2. 解包源码并打补丁
tar xzf "$HERE/BBDown-1.6.3-src.tar.gz" -C "$WORK"
cd "$WORK/BBDown-1.6.3"
patch -p1 < "$HERE/BBDown-login-crossdomain.patch"

# 3. 发布（AOT 单文件，需 clang / zlib1g-dev）
dotnet publish BBDown -r linux-x64 -c Release -o "$OUT"
echo "已生成: $OUT/BBDown"
