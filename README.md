# Emby Premiere Unlock Patch

Emby Server 4.10.x 的 Premiere 解锁补丁工具。仓库只有补丁工具和构建脚本，不含任何 Emby 二进制文件 —— 使用者从 Docker Hub 拉官方镜像，在本地打补丁再打包。

Patch tooling for Emby Server 4.10.x. This repo ships no Emby binaries. You pull the official image, patch two DLLs locally, and rebuild.

## 原理 / How it works

Emby 判断 Premiere 状态的地方有两处，补丁各打一处。

There are two places Premiere status is checked, one patch each.

1. `Emby.Server.Implementations.dll` —— `PluginSecurityManager` 的 `IsSupporter()`、`IsFeatureAllowed()`（两个重载）、`GetRegistrationStatus()` 四个方法改成恒返回「已注册、有效、非试用、永不过期」，不再向 `mb3admin.com` 验证。
2. `Emby.Web.dll` —— 内嵌的 `connectionmanager.js` 里 `getRegistrationInfo()` 不再由浏览器 POST `mb3admin.com/.../validateDevice`，直接返回已验证，网页播放器的「获取 Emby Premiere」提示消失。

第一个是服务端所有付费功能的总闸门：硬件转码走 `CodecManager.AllowHardwareAcceleration()` → `IsFeatureAllowed()`，DVR、Cinema Mode、付费插件同理。

The first patch is the server-side gate for every paid feature. Hardware transcoding calls `CodecManager.AllowHardwareAcceleration()`, which calls `IsFeatureAllowed()`. DVR, Cinema Mode and paid plugins go through the same check.

补丁用 [Mono.Cecil](https://github.com/jbevain/cecil) 改写 IL，不重新编译，不依赖外部验证服务器。

Both are IL rewrites via Mono.Cecil. No recompilation, no external validation server.

## 用法 / Usage

需要 Docker。工具包版本不需要 .NET，从源码构建需要 .NET 8 SDK。

Docker required. The prebuilt package needs no .NET; building from source needs .NET 8 SDK.

用 Release 里的工具包（推荐）/ from the release package (recommended):

```bash
tar xzf emby-premium-patch-tools-linux-x64.tar.gz
cd emby-premium-patch-tools-linux-x64
./build.sh
```

从源码 / from source:

```bash
git clone https://github.com/Narusaka/emby-premium-patch.git
cd emby-premium-patch
./build.sh
```

产出 `emby-premium:latest`。启动方式和官方镜像一样：

The script pulls `emby/embyserver:latest`, extracts `/system`, patches both DLLs and runs `docker build`. Start it like the official image:

```bash
docker run -d --name emby --restart unless-stopped \
  -p 8096:8096 \
  -v /path/to/config:/config \
  -v /path/to/media:/video \
  --device /dev/dri/renderD128 \
  emby-premium:latest
```

已有部署换个镜像名重建容器，`/config` 留着。要别的版本用 `BASE_IMAGE=emby/embyserver:4.10.0.15 ./build.sh`。

Existing deployments only need the image name changed and the container recreated; keep `/config`. For a specific version: `BASE_IMAGE=emby/embyserver:4.10.0.15 ./build.sh`.

## 验证 / Verify

接口 / API:

```bash
TOKEN=xxx   # /config/data/authentication.db, Tokens_2 表 IsActive=1 的 AccessToken

curl -H "X-Emby-Token: $TOKEN" http://127.0.0.1:8096/Plugins/SecurityInfo
# {"SupporterKey":"...","IsMBSupporter":true}

curl -H "X-Emby-Token: $TOKEN" http://127.0.0.1:8096/Plugins/RegistrationRecords/MBSupporter
# {"ExpirationDate":"9999-12-31T...","IsRegistered":true,"IsValid":true,"IsTrial":false}
```

仪表盘 → Premiere 页面显示已订阅、永不过期。

Dashboard → the Premiere page shows a subscription that never expires.

硬件转码：播一个 4K HEVC，然后看

Hardware transcoding: play a 4K HEVC file and check

- 仪表盘 → 活动设备 → 会话 → 硬件加速：Intel Quick Sync
- `config/logs/ffmpeg-transcode-*.txt` 开头 `UseHardwareCodecs: True`，流水线有 `_qsv`
- `docker exec emby sh -c 'cat /proc/$(pgrep ffmpeg)/cmdline | tr "\0" " "'` 里有 `hevc_qsv` / `h264_qsv`

没解锁时是纯软件 `libx264`，4K HEVC 10-bit 在低端 CPU 上跑不动。

Without the patch you get software `libx264`, which cannot keep up with 4K HEVC 10-bit on a low-end CPU.

## 升级 Emby / Upgrading

拉新镜像重跑 `./build.sh`。补丁按方法名和参数类型定位，不认偏移量，4.10.x 内的小版本更新一般直接用；类名或签名变了会报 `not found` 退出，不会产出坏镜像。

Pull the new image and rerun `./build.sh`. Targets are located by method name and parameter types, not offsets, so minor 4.10.x updates usually work as-is. If a class or signature changed, the tool exits with `not found` instead of writing a broken DLL.

## 坑 / Gotchas

**文件权限 000**：从群晖 NAS 的 ACL 文件系统 `COPY` 进镜像的 DLL 可能是 `----------`。root 能读，所以 `--entrypoint` 直跑看不出问题，但官方镜像用 s6 降权到 `daemon` 运行，读不了会报一串 `Could not load file or assembly`。Dockerfile 里的 `RUN chmod 644` 不能省（群晖 Docker 不支持 `COPY --chmod`）。

**Permissions 000**: DLLs copied from a Synology ACL filesystem can land as `----------`. Root reads them fine, so running with `--entrypoint` hides the problem, but the official image drops to `daemon` via s6 and then fails with `Could not load file or assembly`. Keep the `RUN chmod 644` in the Dockerfile; Synology's Docker does not support `COPY --chmod`.

**网页还在显示「获取 Emby Premiere」**：浏览器把验证失败结果缓存在 localStorage（`regInfo-<serverId>`），换镜像后要 Ctrl+Shift+R 强刷。

**The web UI still shows "Get Emby Premiere"**: the browser caches the failed check in localStorage under `regInfo-<serverId>`. Hard refresh with Ctrl+Shift+R after switching images.

**群晖孤儿进程**：容器被 SIGKILL 后 Docker 可能跟丢，Emby 还活着占着 8096，`docker ps` 显示 Exited，宿主机 `ps` 也看不到（独立 PID 命名空间）。用管理员 token 对旧容器 IP `POST /System/Shutdown` 让它退出，再 kill 残留的 `docker-proxy` 释放端口。

**Orphaned process on Synology**: after a SIGKILL, Docker can lose track of the process while Emby keeps holding port 8096. `docker ps` says Exited and the host `ps` shows nothing (separate PID namespace). `POST /System/Shutdown` with an admin token to the old container IP, then kill the leftover `docker-proxy` to free the port.

## 边界 / Limits

- 只解锁服务端和网页客户端。iOS / Android 客户端的解锁是 App 内的内购，跟服务器无关。
- Infuse、Kodi 等第三方客户端本身不受影响。
- HDR 转 SDR 是浏览器限制，与本补丁无关；要真 HDR 用支持 HDR 的客户端直连。
- 仅适用于 4.10.x。4.9 及更早的类结构不同，需自行调整。

- Server and web client only. iOS/Android unlocking is an in-app purchase in the app itself.
- Third-party clients (Infuse, Kodi, etc.) are unaffected.
- HDR-to-SDR tone mapping is a browser limitation, not related to this patch. Use an HDR-capable client for real HDR.
- 4.10.x only. 4.9 and earlier use a different class layout and need adjustments.

## 说明 / Notes

本项目绕过 Premiere 付费验证。Emby Server 本体免费，Premiere 是 Emby LLC 的付费订阅，用于支持开发。如果长期使用且觉得有价值，建议买正版。

This project bypasses the Premiere paywall. Emby Server itself is free; Premiere is a paid subscription from Emby LLC that funds development. If you use it long term and find it valuable, buy a license.

- 仅供个人自托管环境研究授权机制
- 使用后果自负
- 不含也不分发任何 Emby 二进制或受版权保护的资源
- Emby 和 Emby Premiere 是 Emby LLC 的商标，本项目与 Emby LLC 无关

- Intended for personal self-hosted research into the licensing mechanism
- Use at your own risk
- No Emby binaries or copyrighted assets are included or distributed
- Emby and Emby Premiere are trademarks of Emby LLC; this project is not affiliated with Emby LLC
