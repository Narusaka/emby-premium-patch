# Emby Premiere Unlock Patch

针对 **Emby Server 4.10.x**（`emby/embyserver` 官方 Docker 镜像）的 Premiere 解锁补丁构建工具。

**本仓库只包含补丁工具和构建脚本，不包含任何 Emby 的二进制文件。** 使用者自行从 Docker Hub 拉取官方镜像，在本地对两个 DLL 打补丁后重新打包成镜像。

## 原理

Emby 判断 Premiere 状态的逻辑集中在两处，补丁各打一处：

| 补丁 | 目标文件 | 改动 |
|---|---|---|
| 1 | `Emby.Server.Implementations.dll` | `PluginSecurityManager` 的 `IsSupporter()` / `IsFeatureAllowed()` ×2 / `GetRegistrationStatus()` 四个方法改为恒返回「已注册、有效、非试用、永不过期」，不再联网 `mb3admin.com` 验证 |
| 2 | `Emby.Web.dll` | 内嵌的 `connectionmanager.js` 中 `getRegistrationInfo()` 不再由浏览器直接 POST `mb3admin.com/.../validateDevice`，恒返回已验证（去掉网页播放器右上角「获取 Emby Premiere」提示） |

补丁 1 是服务端所有付费功能的总闸门：硬件转码（QSV / VAAPI / NVENC）走 `CodecManager.AllowHardwareAcceleration()` → `IsFeatureAllowed()`，DVR、Cinema Mode、付费插件同理。

补丁用 [Mono.Cecil](https://github.com/jbevain/cecil) 直接改写 IL，不重新编译，不依赖任何外部验证服务器。

## 前置条件

- Docker
- .NET 8 SDK（`dotnet`）
- 能拉到 `emby/embyserver:latest`（或用 `BASE_IMAGE=...` 指定其它版本）

## 快速开始

```bash
git clone https://github.com/Narusaka/emby-premium-patch.git && cd emby-premium-patch
./build.sh                        # 产出镜像 emby-premium:latest
```

`build.sh` 做的事：从官方镜像抽出两个 DLL → 跑两个补丁工具 → `docker build`。

然后用和官方镜像完全相同的方式启动：

```bash
docker run -d --name emby --restart unless-stopped \
  -p 8096:8096 \
  -v /path/to/config:/config \
  -v /path/to/media:/video \
  --device /dev/dri/renderD128 \
  emby-premium:latest
```

已有部署只需把镜像名换掉重建容器，`/config` 保留即可。

## 验证是否生效

**1. 看接口**（需要一个已登录的 token，或直接看仪表盘）

```bash
TOKEN=xxx   # /config/data/authentication.db 的 Tokens_2 表里 IsActive=1 的 AccessToken
curl -H "X-Emby-Token: $TOKEN" http://127.0.0.1:8096/Plugins/SecurityInfo
# 期望: {"SupporterKey":"...","IsMBSupporter":true}

curl -H "X-Emby-Token: $TOKEN" http://127.0.0.1:8096/Plugins/RegistrationRecords/MBSupporter
# 期望: {"ExpirationDate":"9999-12-31T...","IsRegistered":true,"IsValid":true,"IsTrial":false}
```

**2. 仪表盘** → Premiere 页面显示已订阅、永不过期。

**3. 播放一个 4K HEVC 片源**，然后任选一种确认在用硬件转码：

- 仪表盘 → 活动设备 → 点进会话 → 「硬件加速：Intel Quick Sync」
- `config/logs/ffmpeg-transcode-*.txt` 开头有 `UseHardwareCodecs: True`，流水线里有 `_qsv`
- `docker exec emby sh -c 'cat /proc/$(pgrep ffmpeg)/cmdline | tr "\0" " "'` 命令行里有 `hevc_qsv` / `h264_qsv`

没有解锁时这里会是纯软件 `libx264`，4K HEVC 10-bit 在低端 CPU 上根本跑不动。

## 升级 Emby 后

拉新镜像后重跑一遍 `./build.sh` 即可。补丁按**方法名和参数个数**定位目标，不依赖偏移量，对 4.10.x 内的小版本更新应该都能直接用；如果 Emby 改了类名或方法签名，补丁工具会报 `not found` 而不是产出坏文件。

## 踩坑记录

**文件权限 000**：从某些文件系统（群晖 NAS 的 ACL）`COPY` 进镜像的 DLL 可能是 `----------`，root 能读所以直接 `docker run --entrypoint` 看不出问题，但官方镜像用 s6 降权到 `daemon` 用户运行 Emby，读不了就报一串 `Could not load file or assembly`。Dockerfile 里的 `RUN chmod 644` 不能省（群晖的 Docker 不支持 BuildKit 的 `COPY --chmod`）。

**网页端仍显示「获取 Emby Premiere」**：浏览器把旧的验证失败结果缓存在 localStorage（key 形如 `regInfo-<serverId>`），换镜像后要 **Ctrl+Shift+R 强刷**一次。

**群晖 Container Manager 的孤儿进程**：容器被 SIGKILL 后 Docker 可能跟丢进程，Emby 还活着占着 8096，`docker ps` 却显示 Exited，宿主机 `ps` 也看不到（独立 PID 命名空间）。处理：用管理员 token 对旧容器 IP `POST /System/Shutdown` 让它自己退出，再 `kill` 残留的 `docker-proxy` 释放端口。

## 已知边界

- 只解锁 **服务端** Premiere 和 **网页客户端**的提示。iOS / Android 客户端的解锁是 App 自己的内购，与服务器无关。
- 手机 App、Infuse、Kodi 等客户端本身不受影响，该能用的一样能用。
- HDR 转码到 SDR 是浏览器限制，和本补丁无关；要看真 HDR 用支持 HDR 的客户端直连播放。

## 说明

本项目通过修改 Emby Server 的授权检查逻辑绕过 Premiere 付费验证。Emby Server 本体可免费下载，Premiere 是 Emby LLC 的付费订阅，用于支持开发。**如果你长期使用且觉得有价值，请考虑购买正版。**

- 仅供个人自托管环境学习、研究授权机制使用
- 使用者自行承担因使用本工具产生的任何后果
- 本仓库不附带、不分发任何 Emby 的二进制文件或受版权保护的资源
- Emby、Emby Premiere 是 Emby LLC 的商标，本项目与 Emby LLC 无关
