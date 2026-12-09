# syntax=docker/dockerfile:1
#
# The unified IntoChat OS image (Kernel + embedded Flutter web shell).
#
# Build (repo root):
#   docker build -f src/IntoChat.OS.Kernel/Dockerfile -t os:local .
#
# No secrets are baked into this image. Managed identity + Key Vault are injected at run/deploy:
#
#   AZURE_CLIENT_ID                 user-assigned managed identity for the container app
#   IntoChatOS__Topology            cloud
#   IntoChatOS__Cloud__Storage      the storage account (blob URI: clustering, reminders, grain state, signal queues)
#   IntoChatOS__Cloud__KeyVault     Key Vault URI resolved by the managed identity (secrets as configuration)
#   ConnectionStrings__qdrant       Endpoint=http://qdrant:6334;Key=...
#
# Ports: 8080 silo HTTP (static web shell + broker + health).

FROM debian:bookworm-slim AS ui-build
RUN apt-get update \
    && apt-get install -y --no-install-recommends brotli ca-certificates curl git unzip xz-utils \
    && rm -rf /var/lib/apt/lists/*
ARG FLUTTER_VERSION=3.47.6
RUN curl -fsSL "https://storage.googleapis.com/flutter_infra_release/releases/stable/linux/flutter_linux_${FLUTTER_VERSION}-stable.tar.xz" \
        | tar -xJ -C /opt \
    && git config --global --add safe.directory /opt/flutter
ENV PATH="/opt/flutter/bin:${PATH}"
RUN flutter --version && flutter precache --web
WORKDIR /workspace
COPY ui/pubspec.yaml ui/pubspec.lock ./
RUN flutter pub get --enforce-lockfile
COPY ui/ ./
# --no-wasm-dry-run: the dry run is a second whole-program compile (dart2wasm) beside dart2js, and the two together
# exhausted the release runner's memory. The JavaScript build ships; the dry run only prints a hint.
RUN flutter build web --release --base-href "/" --no-tree-shake-icons --no-pub --no-wasm-dry-run \
    && rm -rf /workspace/.dart_tool

FROM mcr.microsoft.com/dotnet/sdk:11.0.100 AS build
WORKDIR /src
ARG GITHUB_ACTOR=intochat

COPY nuget.config Directory.Build.props Directory.Build.targets Directory.Packages.props Intochat.OS.slnx global.json .editorconfig ./
COPY src/ ./src/
COPY framework/ ./framework/

RUN --mount=type=cache,target=/root/.nuget/packages \
    dotnet publish src/IntoChat.OS.Kernel/IntoChat.OS.Kernel.csproj \
      --configfile nuget.config \
      -c Release \
      -r linux-x64 \
      --self-contained false \
      -p:PublishAot=false \
      -p:CodeGraphRefresh=false \
      -p:DebugType=none \
      -o /out/silo \
      --nologo \
    && dotnet publish src/IntoChat.OS.Sandbox/IntoChat.OS.Sandbox.csproj \
      --configfile nuget.config \
      -c Release \
      -r linux-x64 \
      --self-contained false \
      -p:CodeGraphRefresh=false \
      -p:DebugType=none \
      -o /out/unithost \
      --nologo \
    && rm -rf /src/artifacts

FROM mcr.microsoft.com/dotnet/aspnet:11.0.0 AS prebuilt
WORKDIR /app

COPY artifacts/prebuilt/silo /app/silo
COPY artifacts/prebuilt/unithost /app/unithost
COPY ui/build/web /app/wwwroot

ENV ASPNETCORE_ENVIRONMENT=Production \
    ASPNETCORE_URLS=http://0.0.0.0:8080 \
    IntoChatOS__Topology=cloud \
    DOTNET_EnableDiagnostics=0

EXPOSE 8080

USER $APP_UID
ENTRYPOINT ["dotnet", "/app/silo/IntoChat.OS.Kernel.dll"]

FROM mcr.microsoft.com/dotnet/aspnet:11.0.0 AS final
WORKDIR /app

COPY --from=build /out/silo /app/silo
COPY --from=build /out/unithost /app/unithost
COPY --from=ui-build /workspace/build/web /app/wwwroot

# The image enables the OS catalog; configuration may disable modules
# (IntoChatOS__Modules__{id}__Enabled=false).
# The image listens on every interface. Without a sign-in module the kernel then refuses to start unless
# IntoChatOS__Auth__Username and IntoChatOS__Auth__Password are set (a single owner) or
# IntoChatOS__Auth__AllowOpenOnNetwork=true; registration is not served on this address either way.
ENV ASPNETCORE_ENVIRONMENT=Production \
    ASPNETCORE_URLS=http://0.0.0.0:8080 \
    IntoChatOS__Topology=cloud \
    DOTNET_EnableDiagnostics=0

EXPOSE 8080

USER $APP_UID
ENTRYPOINT ["dotnet", "/app/silo/IntoChat.OS.Kernel.dll"]
