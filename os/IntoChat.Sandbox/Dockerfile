FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src
COPY . .
RUN dotnet publish os/IntoChat.Sandbox/IntoChat.Sandbox.csproj -c Release -o /app/publish --no-restore || dotnet publish os/IntoChat.Sandbox/IntoChat.Sandbox.csproj -c Release -o /app/publish

FROM mcr.microsoft.com/dotnet/aspnet:11.0 AS runtime
WORKDIR /app/sandbox
COPY --from=build /app/publish ./
ENV ASPNETCORE_URLS=http://+:8081
EXPOSE 8081
USER app
ENTRYPOINT ["dotnet", "IntoChat.OS.Sandbox.dll"]
