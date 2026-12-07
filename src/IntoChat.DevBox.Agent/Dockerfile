# syntax=docker/dockerfile:1
#
# IntoChat DevBox Agent container (SDK + git + gh + Roslyn + Aspire OTLP supervisor).
#
# Build (repo root):
#   docker build -f src/IntoChat.DevBox.Agent/Dockerfile -t intochat-devbox-agent:local .

FROM mcr.microsoft.com/dotnet/sdk:11.0.100 AS build
WORKDIR /src

COPY nuget.config Directory.Build.props Directory.Build.targets Directory.Packages.props Intochat.OS.slnx global.json VERSION .editorconfig ./
COPY src/IntoChat.OS/ ./src/IntoChat.OS/
COPY src/IntoChat.OS.Contracts/ ./src/IntoChat.OS.Contracts/
COPY src/IntoChat.OS.ServiceDefaults/ ./src/IntoChat.OS.ServiceDefaults/
COPY src/IntoChat.OS.Host/ ./src/IntoChat.OS.Host/
COPY src/IntoChat.OS.UI/ ./src/IntoChat.OS.UI/
COPY src/IntoChat.DevBox.Agent/ ./src/IntoChat.DevBox.Agent/
COPY src/Modules/AI/Generators/ ./src/Modules/AI/Generators/
COPY src/Modules/AI/Models/models.json ./src/Modules/AI/Models/models.json
COPY src/Modules/Identity/Contracts/ ./src/Modules/Identity/Contracts/
COPY src/Modules/AI/Contracts/ ./src/Modules/AI/Contracts/
COPY src/Modules/Infrastructure/Contracts/ ./src/Modules/Infrastructure/Contracts/
COPY src/Modules/Workspace/Contracts/ ./src/Modules/Workspace/Contracts/
COPY src/Modules/Workspace/DevBox/DevBoxWorkspaceCore.cs ./src/Modules/Workspace/DevBox/DevBoxWorkspaceCore.cs
COPY src/Modules/Roslyn/Contracts/ ./src/Modules/Roslyn/Contracts/
COPY src/Modules/Roslyn/ ./src/Modules/Roslyn/
COPY src/Modules/Plugins/Contracts/ ./src/Modules/Plugins/Contracts/
COPY framework/src/ ./framework/src/

ARG NUGET_TOKEN=""

RUN --mount=type=cache,target=/root/.nuget/packages \
    --mount=type=secret,id=nuget_token,required=false \
    TOKEN="${NUGET_TOKEN}"; \
    if [ -z "${TOKEN}" ] && [ -f /run/secrets/nuget_token ] && [ -s /run/secrets/nuget_token ]; then \
        TOKEN="$(cat /run/secrets/nuget_token)"; \
    fi; \
    dotnet nuget remove source local --configfile nuget.config >/dev/null 2>&1 || true; \
    dotnet nuget remove source local-feed --configfile nuget.config >/dev/null 2>&1 || true; \
    if [ -n "${TOKEN}" ]; then \
        dotnet nuget update source github \
            --username "intochat" \
            --password "${TOKEN}" \
            --store-password-in-clear-text \
            --configfile nuget.config >/dev/null 2>&1 || true; \
    fi \
    && dotnet publish src/IntoChat.DevBox.Agent/IntoChat.DevBox.Agent.csproj \
      -c Release \
      --no-self-contained \
      -p:CodeGraphRefresh=false \
      -p:DebugType=none \
      -o /out/devbox-agent \
      --nologo \
    && rm -rf /src/artifacts /src/nuget.config

FROM mcr.microsoft.com/dotnet/sdk:11.0.100 AS final
WORKDIR /app

RUN apt-get update \
    && apt-get install -y --no-install-recommends git curl ca-certificates gnupg \
    && curl -fsSL https://cli.github.com/packages/githubcli-archive-keyring.gpg \
       | dd of=/usr/share/keyrings/githubcli-archive-keyring.gpg \
    && chmod go+r /usr/share/keyrings/githubcli-archive-keyring.gpg \
    && echo "deb [arch=$(dpkg --print-architecture) signed-by=/usr/share/keyrings/githubcli-archive-keyring.gpg] https://cli.github.com/packages stable main" \
       > /etc/apt/sources.list.d/github-cli.list \
    && apt-get update \
    && apt-get install -y --no-install-recommends gh \
    && rm -rf /var/lib/apt/lists/*

RUN mkdir -p /workspaces /tmp/intochat-build \
    && chown -R 1000:1000 /app /workspaces /tmp/intochat-build

COPY --from=build --chown=1000:1000 /out/devbox-agent /app

ENV ASPNETCORE_ENVIRONMENT=Production \
    ASPNETCORE_URLS=http://0.0.0.0:8080 \
    INTOCHAT_DEVBOX_WORKSPACES_ROOT=/workspaces \
    INTOCHAT_BUILD_OVERLAY_ROOT=/tmp/intochat-build \
    DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    DOTNET_NOLOGO=1

VOLUME ["/workspaces"]
EXPOSE 8080

USER 1000
ENTRYPOINT ["dotnet", "/app/IntoChat.DevBox.Agent.dll"]
