[简体中文](README.zh-CN.md) | **English**

# Emby Premiere Unlock Patch

Patch tooling for Emby Server 4.10.x. This repo ships no Emby binaries — you pull the official image from Docker Hub, patch two DLLs locally, and rebuild.

## How it works

Premiere status is checked in two places, one patch each.

1. `Emby.Server.Implementations.dll` — four methods in `PluginSecurityManager` become constant returns: `IsSupporter()`, both `IsFeatureAllowed()` overloads, and `GetRegistrationStatus()`. They report registered, valid, non-trial, never expiring, with no call to `mb3admin.com`.
2. `Emby.Web.dll` — `getRegistrationInfo()` in the embedded `connectionmanager.js` no longer POSTs to `mb3admin.com/.../validateDevice`. It returns verified immediately, so the "Get Emby Premiere" prompt in the web player disappears.

The first patch is the server-side gate for every paid feature. Hardware transcoding calls `CodecManager.AllowHardwareAcceleration()`, which calls `IsFeatureAllowed()`. DVR, Cinema Mode and paid plugins go through the same check.

Both are IL rewrites via [Mono.Cecil](https://github.com/jbevain/cecil). No recompilation, no external validation server.

## Usage

Docker required. The prebuilt package needs no .NET; building from source needs the .NET 8 SDK.

From the release package (recommended):

```bash
tar xzf emby-premium-patch-tools-linux-x64.tar.gz
cd emby-premium-patch-tools-linux-x64
./build.sh
```

From source:

```bash
git clone https://github.com/Narusaka/emby-premium-patch.git
cd emby-premium-patch
./build.sh
```

Produces `emby-premium:latest`. Start it like the official image:

```bash
docker run -d --name emby --restart unless-stopped \
  -p 8096:8096 \
  -v /path/to/config:/config \
  -v /path/to/media:/video \
  --device /dev/dri/renderD128 \
  emby-premium:latest
```

Existing deployments only need the image name changed and the container recreated; keep `/config`. For a specific version: `BASE_IMAGE=emby/embyserver:4.10.0.15 ./build.sh`.

## Verify

API:

```bash
TOKEN=xxx   # AccessToken from /config/data/authentication.db, table Tokens_2, IsActive=1

curl -H "X-Emby-Token: $TOKEN" http://127.0.0.1:8096/Plugins/SecurityInfo
# {"SupporterKey":"...","IsMBSupporter":true}

curl -H "X-Emby-Token: $TOKEN" http://127.0.0.1:8096/Plugins/RegistrationRecords/MBSupporter
# {"ExpirationDate":"9999-12-31T...","IsRegistered":true,"IsValid":true,"IsTrial":false}
```

Dashboard → the Premiere page shows a subscription that never expires.

Hardware transcoding: play a 4K HEVC file and check

- Dashboard → Active Devices → session → Hardware acceleration: Intel Quick Sync
- `config/logs/ffmpeg-transcode-*.txt` starts with `UseHardwareCodecs: True` and the pipeline contains `_qsv`
- `docker exec emby sh -c 'cat /proc/$(pgrep ffmpeg)/cmdline | tr "\0" " "'` contains `hevc_qsv` / `h264_qsv`

Without the patch you get software `libx264`, which cannot keep up with 4K HEVC 10-bit on a low-end CPU.

## Upgrading Emby

Pull the new image and rerun `./build.sh`. Targets are located by method name and parameter types, not offsets, so minor 4.10.x updates usually work as-is. If a class or signature changed, the tool exits with `not found` instead of writing a broken DLL.

## Gotchas

**Permissions 000**: DLLs copied from a Synology ACL filesystem can land as `----------`. Root reads them fine, so running with `--entrypoint` hides the problem, but the official image drops to `daemon` via s6 and then fails with `Could not load file or assembly`. Keep the `RUN chmod 644` in the Dockerfile; Synology's Docker does not support `COPY --chmod`.

**The web UI still shows "Get Emby Premiere"**: the browser caches the failed check in localStorage under `regInfo-<serverId>`. Hard refresh with Ctrl+Shift+R after switching images.

**Orphaned process on Synology**: after a SIGKILL, Docker can lose track of the process while Emby keeps holding port 8096. `docker ps` says Exited and the host `ps` shows nothing (separate PID namespace). `POST /System/Shutdown` with an admin token to the old container IP, then kill the leftover `docker-proxy` to free the port.

## Limits

- Server and web client only. iOS/Android unlocking is an in-app purchase in the app itself.
- Third-party clients (Infuse, Kodi, etc.) are unaffected.
- HDR-to-SDR tone mapping is a browser limitation, not related to this patch. Use an HDR-capable client for real HDR.
- 4.10.x only. 4.9 and earlier use a different class layout and need adjustments.

## Notes

This project bypasses the Premiere paywall. Emby Server itself is free; Premiere is a paid subscription from Emby LLC that funds development. If you use it long term and find it valuable, buy a license.

- Intended for personal self-hosted research into the licensing mechanism
- Use at your own risk
- No Emby binaries or copyrighted assets are included or distributed
- Emby and Emby Premiere are trademarks of Emby LLC; this project is not affiliated with Emby LLC
