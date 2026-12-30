#!/usr/bin/env bash
# 一键构建：从 Emby 官方镜像抽取 DLL -> 打补丁 -> 构建 docker 镜像
# 用法: ./build.sh [镜像标签，默认 emby-premium:latest]
set -euo pipefail

TAG="${1:-emby-premium:latest}"
BASE_IMAGE="${BASE_IMAGE:-emby/embyserver:latest}"
HERE="$(cd "$(dirname "$0")" && pwd)"
cd "$HERE"

command -v docker >/dev/null || { echo "需要 docker"; exit 1; }
command -v dotnet  >/dev/null || { echo "需要 .NET 8 SDK (dotnet)"; exit 1; }

echo "==> [1/4] 从 ${BASE_IMAGE} 抽取 /system（补丁工具需要完整依赖来解析类型）"
rm -rf extract build && mkdir -p extract build
CID="$(docker create "$BASE_IMAGE")"
trap 'docker rm -f "$CID" >/dev/null 2>&1 || true; rm -f Emby.Server.Implementations.dll Emby.Web.dll' EXIT
docker cp "$CID:/system/." extract/
# 从官方镜像拷出的文件权限是正常的；若来自其它途径可能是 000，这里兜底
chmod 644 extract/*.dll

echo "==> [2/4] 补丁 1/2：PluginSecurityManager（服务端 Premium 判定恒为已注册）"
dotnet run --project patch-emby -- extract/Emby.Server.Implementations.dll build/Emby.Server.Implementations.dll

echo "==> [3/4] 补丁 2/2：connectionmanager.js（网页端不再向 mb3admin 做设备验证）"
dotnet run --project patch-web -- extract/Emby.Web.dll build/Emby.Web.dll
chmod 644 build/*.dll

echo "==> [4/4] 构建 Docker 镜像 ${TAG}"
cp build/Emby.Server.Implementations.dll build/Emby.Web.dll ./
docker build -t "$TAG" .

echo
echo "完成: ${TAG}"
echo "启动示例:"
echo "  docker run -d --name emby --restart unless-stopped -p 8096:8096 \\"
echo "    -v /path/to/config:/config -v /path/to/media:/video \\"
echo "    --device /dev/dri/renderD128 ${TAG}"
