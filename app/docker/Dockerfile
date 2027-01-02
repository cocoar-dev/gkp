# The one image: HTTP API, engine and user interface, and in import/ the import tool, which runs as a container of its own. The context is the root of the repository:
#   docker build -f app/docker/Dockerfile -t gkp:local .

# Debian bookworm has an older glibc than the runtime image, which a shared library needs.
FROM rust:1.99.1-slim-bookworm AS engine
WORKDIR /src
COPY Cargo.toml Cargo.lock ./
COPY crates/ crates/
RUN cargo build --locked --release -p gkp-ffi \
 && strip --strip-debug target/release/libgkp_engine.so

FROM node:22-slim AS ui
ENV CI=true
RUN corepack enable
# Laid out as in the repository: the build reads the reference data.
WORKDIR /src/app/ui
COPY database/reference/ /src/database/reference/
COPY app/ui/ ./
RUN pnpm install --frozen-lockfile && pnpm build

FROM mcr.microsoft.com/dotnet/sdk:11.0.101 AS platform
ARG TARGETARCH
ARG VERSION=0.0.0
WORKDIR /src
COPY global.json Directory.Build.props Directory.Packages.props .editorconfig ./
COPY app/Gkp.Engine/Gkp.Engine.csproj app/Gkp.Engine/
COPY app/Gkp.Platform/Gkp.Platform.csproj app/Gkp.Platform/
RUN dotnet restore app/Gkp.Platform/Gkp.Platform.csproj
COPY app/Gkp.Engine/ app/Gkp.Engine/
COPY app/Gkp.Platform/ app/Gkp.Platform/
COPY database/ database/
COPY --from=engine /src/target/release/libgkp_engine.so /engine/
RUN case "$TARGETARCH" in amd64) rid=linux-x64 ;; arm64) rid=linux-arm64 ;; *) echo "Unsupported: $TARGETARCH" >&2; exit 1 ;; esac \
 && dotnet publish app/Gkp.Platform/Gkp.Platform.csproj -c Release -o /out --no-restore \
      -p:SkipCargoBuild=true -p:EngineRid=$rid -p:EngineSource=/engine/libgkp_engine.so -p:Version=$VERSION

FROM mcr.microsoft.com/dotnet/sdk:11.0.101 AS import
ARG TARGETARCH
ARG VERSION=0.0.0
WORKDIR /src
COPY global.json Directory.Build.props Directory.Packages.props .editorconfig ./
COPY database/reference/ database/reference/
COPY tools/Gkp.Import/ tools/Gkp.Import/
# For one platform only: DuckDB brings a library of 100 MB for each.
RUN case "$TARGETARCH" in amd64) rid=linux-x64 ;; arm64) rid=linux-arm64 ;; *) echo "Unsupported: $TARGETARCH" >&2; exit 1 ;; esac \
 && dotnet publish tools/Gkp.Import/Gkp.Import.csproj -c Release -o /out -r $rid --no-self-contained -p:Version=$VERSION

FROM mcr.microsoft.com/dotnet/aspnet:11.0
# Without them the image has the name and the description of Ubuntu, on which it stands.
LABEL org.opencontainers.image.title="GKP" \
  org.opencontainers.image.description="A catalog of places that brings together what several sources know, and lets people correct it"
WORKDIR /app
COPY --from=platform /out ./
COPY --from=ui /src/app/ui/dist ./wwwroot/
COPY --from=import /out ./import/
ENV ASPNETCORE_ENVIRONMENT=Production ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
USER $APP_UID
# The image has no tool for HTTP, but its shell can open a connection.
HEALTHCHECK --interval=15s --timeout=5s --start-period=30s --start-interval=1s --retries=3 \
  CMD ["bash", "-c", "exec 3<>/dev/tcp/127.0.0.1/${ASPNETCORE_HTTP_PORTS%%;*} && printf 'GET /health/ready HTTP/1.0\\r\\n\\r\\n' >&3 && read -r _ status _ <&3 && [ \"$status\" = 200 ]"]
ENTRYPOINT ["dotnet", "Gkp.Platform.dll"]
