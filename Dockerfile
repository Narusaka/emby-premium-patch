# 由 build.sh 生成：Emby 官方镜像 + 两个打完补丁的 DLL
# chmod 644 不能省：从某些文件系统（群晖 NAS ACL）拷进来的文件可能是 000 权限，
# 官方镜像用 s6 降权到 daemon 用户运行 Emby，读不了就会报一串 Could not load file or assembly。
FROM emby/embyserver:latest
COPY ./Emby.Server.Implementations.dll /system/Emby.Server.Implementations.dll
COPY ./Emby.Web.dll /system/Emby.Web.dll
RUN chmod 644 /system/Emby.Server.Implementations.dll /system/Emby.Web.dll
