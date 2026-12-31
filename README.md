**简体中文** | [English](docs/README.en.md)

# Emby Premiere 解锁补丁

Emby Server 4.10.x 的 Premiere 解锁补丁工具。仓库只有补丁工具和构建脚本，不含任何 Emby 二进制文件 —— 使用者从 Docker Hub 拉官方镜像，在本地打补丁再打包。

## 原理

Emby 判断 Premiere 状态的地方有两处，补丁各打一处。

1. `Emby.Server.Implementations.dll` —— `PluginSecurityManager` 的 `IsSupporter()`、`IsFeatureAllowed()`（两个重载）、`GetRegistrationStatus()` 四个方法改成恒返回「已注册、有效、非试用、永不过期」，不再向 `mb3admin.com` 验证。
2. `Emby.Web.dll` —— 内嵌的 `connectionmanager.js` 里 `getRegistrationInfo()` 不再由浏览器 POST `mb3admin.com/.../validateDevice`，直接返回已验证，网页播放器的「获取 Emby Premiere」提示消失。

第一个是服务端所有付费功能的总闸门：硬件转码走 `CodecManager.AllowHardwareAcceleration()` → `IsFeatureAllowed()`，DVR、Cinema Mode、付费插件同理。

补丁用 [Mono.Cecil](https://github.com/jbevain/cecil) 改写 IL，不重新编译，不依赖外部验证服务器。

## 用法

需要 Docker。工具包版本不需要 .NET，从源码构建需要 .NET 8 SDK。

用 Release 里的工具包（推荐）：

```bash
tar xzf emby-premium-patch-tools-linux-x64.tar.gz
cd emby-premium-patch-tools-linux-x64
./build.sh
```

从源码：

```bash
git clone https://github.com/Narusaka/emby-premium-patch.git
cd emby-premium-patch
./build.sh
```

产出 `emby-premium:latest`。启动方式和官方镜像一样：

```bash
docker run -d --name emby --restart unless-stopped \
  -p 8096:8096 \
  -v /path/to/config:/config \
  -v /path/to/media:/video \
  --device /dev/dri/renderD128 \
  emby-premium:latest
```

已有部署换个镜像名重建容器，`/config` 留着。要别的版本用 `BASE_IMAGE=emby/embyserver:4.10.0.15 ./build.sh`。

## 验证

接口：

```bash
TOKEN=xxx   # /config/data/authentication.db, Tokens_2 表 IsActive=1 的 AccessToken

curl -H "X-Emby-Token: $TOKEN" http://127.0.0.1:8096/Plugins/SecurityInfo
# {"SupporterKey":"...","IsMBSupporter":true}

curl -H "X-Emby-Token: $TOKEN" http://127.0.0.1:8096/Plugins/RegistrationRecords/MBSupporter
# {"ExpirationDate":"9999-12-31T...","IsRegistered":true,"IsValid":true,"IsTrial":false}
```

仪表盘 → Premiere 页面显示已订阅、永不过期。

硬件转码：播一个 4K HEVC，然后看

- 仪表盘 → 活动设备 → 会话 → 硬件加速：Intel Quick Sync
- `config/logs/ffmpeg-transcode-*.txt` 开头 `UseHardwareCodecs: True`，流水线有 `_qsv`
- `docker exec emby sh -c 'cat /proc/$(pgrep ffmpeg)/cmdline | tr "\0" " "'` 里有 `hevc_qsv` / `h264_qsv`

没解锁时是纯软件 `libx264`，4K HEVC 10-bit 在低端 CPU 上跑不动。

## 升级 Emby

拉新镜像重跑 `./build.sh`。补丁按方法名和参数类型定位，不认偏移量，4.10.x 内的小版本更新一般直接用；类名或签名变了会报 `not found` 退出，不会产出坏镜像。

## 坑

**文件权限 000**：从群晖 NAS 的 ACL 文件系统 `COPY` 进镜像的 DLL 可能是 `----------`。root 能读，所以 `--entrypoint` 直跑看不出问题，但官方镜像用 s6 降权到 `daemon` 运行，读不了会报一串 `Could not load file or assembly`。Dockerfile 里的 `RUN chmod 644` 不能省（群晖 Docker 不支持 `COPY --chmod`）。

**网页还在显示「获取 Emby Premiere」**：浏览器把验证失败结果缓存在 localStorage（`regInfo-<serverId>`），换镜像后要 Ctrl+Shift+R 强刷。

**群晖孤儿进程**：容器被 SIGKILL 后 Docker 可能跟丢，Emby 还活着占着 8096，`docker ps` 显示 Exited，宿主机 `ps` 也看不到（独立 PID 命名空间）。用管理员 token 对旧容器 IP `POST /System/Shutdown` 让它退出，再 kill 残留的 `docker-proxy` 释放端口。

## 边界

- 只解锁服务端和网页客户端。iOS / Android 客户端的解锁是 App 内的内购，跟服务器无关。
- Infuse、Kodi 等第三方客户端本身不受影响。
- HDR 转 SDR 是浏览器限制，与本补丁无关；要真 HDR 用支持 HDR 的客户端直连。
- 仅适用于 4.10.x。4.9 及更早的类结构不同，需自行调整。

## 说明

本项目绕过 Premiere 付费验证。Emby Server 本体免费，Premiere 是 Emby LLC 的付费订阅，用于支持开发。如果长期使用且觉得有价值，建议买正版。

- 仅供个人自托管环境研究授权机制
- 使用后果自负
- 不含也不分发任何 Emby 二进制或受版权保护的资源
- Emby 和 Emby Premiere 是 Emby LLC 的商标，本项目与 Emby LLC 无关
