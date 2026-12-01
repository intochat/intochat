# syntax=docker/dockerfile:1
#
# The unified IntoChat OS image (Kernel + embedded Flutter web shell + ArtCraft bundles).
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
ARG FLUTTER_VERSION=3.47.2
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
    && rm -rf /workspace/.dart_tool \
    && for spec in \
        "photocraft:0.21.0" \
        "filmcraft:0.18.0" \
        "vectorcraft:0.22.0" \
        "lightcraft:0.19.0" \
        "effectcraft:0.22.0" \
        "designcraft:0.18.0" \
        "pdfcraft:0.19.0" \
        "wordcraft:0.16.0" \
        "soundcraft:0.18.0" \
        "deckcraft:0.16.0" \
        "cadcraft:0.18.0" \
        "gridcraft:0.17.0" \
        "figcraft:0.16.0" \
        "texturecraft:0.4.0" \
        "materialcraft:0.2.0"; do \
      app="${spec%%:*}"; ver="${spec##*:}"; \
      mkdir -p "/workspace/build/web/artcraft/${app}" "/tmp/artcraft-${app}"; \
      curl -fsSL "https://github.com/storytold/${app}/releases/download/v${ver}/${app}-web-${ver}.zip" -o "/tmp/artcraft-${app}.zip" \
      && unzip -q "/tmp/artcraft-${app}.zip" -d "/tmp/artcraft-${app}" \
      && cp -r "/tmp/artcraft-${app}/${app}-web-${ver}/." "/workspace/build/web/artcraft/${app}/" \
      && rm -rf "/tmp/artcraft-${app}" "/tmp/artcraft-${app}.zip"; \
    done

# The studios are served by ArtCraftWebEndpoints (base href, VFS bridge, MIME types, cache policy). Two build-time steps:
# 1. Every static relative import of each bundle must resolve as the endpoint resolves it (ArtCraftBundleLayout.Resolve: the
#    path itself, or a nested ./snippets/ import from the bundle root), so a release whose modules would not load fails here.
# 2. Brotli and gzip sidecars for the compressible assets (ArtCraftBundleLayout's list); the endpoint sends them as they are.
#    PhotoCraft's app/*.part-* are gzip data already and are served byte for byte. The wasm modules are hundreds of MB:
#    brotli -q 11 over them one at a time took 26 minutes and timed the release out, so the files compress in parallel at
#    -q 10 (about half the time of -q 11, under 4% larger).
RUN <<'ARTCRAFT'
set -eu
for bundle in /workspace/build/web/artcraft/*/; do
  find "$bundle" -type f \( -name '*.html' -o -name '*.js' -o -name '*.mjs' \) | while read -r file; do
    dir=$(dirname "$file")
    grep -oE "(from|import|module_or_path:|src=|href=)[[:space:]]*\(?[[:space:]]*['\"]\./[^'\"?#[:space:]]+\.(m?js|wasm)['\"]" "$file" \
      | grep -oE "\./[^'\"]+" | while read -r ref; do
        rel=${ref#./}
        [ -f "$dir/$rel" ] && continue
        case "$rel" in snippets/*) [ -f "$bundle$rel" ] && continue ;; esac
        echo "artcraft: ${file#/workspace/build/web/} imports $ref, which its bundle does not hold" >&2
        exit 1
      done
  done
done
find /workspace/build/web/artcraft -type f \( -name '*.wasm' -o -name '*.js' -o -name '*.mjs' -o -name '*.css' -o -name '*.svg' -o -name '*.json' -o -name '*.txt' \) \
  -print0 | xargs -0 -n 1 -P "$(nproc)" sh -c 'gzip -9 -k -f "$1" && brotli -q 10 -k -f "$1"' _
ARTCRAFT

FROM mcr.microsoft.com/dotnet/sdk:11.0.100 AS build
WORKDIR /src
ARG GITHUB_ACTOR=intochat

COPY nuget.config Directory.Build.props Directory.Build.targets Directory.Packages.props Intochat.OS.slnx global.json VERSION .editorconfig ./
COPY deploy/ ./deploy/
COPY scripts/ ./scripts/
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

FROM mcr.microsoft.com/dotnet/aspnet:11.0.0 AS final
WORKDIR /app

COPY --from=build /out/silo /app/silo
COPY --from=build /out/unithost /app/unithost
COPY --from=ui-build /workspace/build/web /app/wwwroot

# The image enables the OS catalog; configuration may disable modules
# (IntoChatOS__Modules__{id}__Enabled=false).
# A production own machine (IntoChatOS__Platform__Parts__Role=Own) must set IntoChatOS__Platform__Parts__Custody=Tpm
# (Windows + TPM) or IntoChatOS__Platform__Parts__ConfiguredCustodyAcknowledged=true, or it refuses to start (R81).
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
