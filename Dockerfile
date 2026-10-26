# syntax=docker/dockerfile:1

# -----------------------------------------------------------------------------
# Stage 1: Base runtime image (Ubuntu 24.04 glibc + ca-certificates + bsdtar)
# -----------------------------------------------------------------------------
FROM mcr.microsoft.com/dotnet/runtime-deps:10.0-noble AS runtime-base

RUN apt-get update \
    && apt-get install -y --no-install-recommends libarchive-tools \
    && rm -rf /var/lib/apt/lists/* \
    && mkdir -p /app /spt /config

WORKDIR /app

ENV AppPaths__AppDataDirectory=/config \
    CHECKMODS_HOST=0.0.0.0 \
    CHECKMODS_PORT=37194 \
    CHECKMODS_NO_BROWSER=true \
    DOTNET_RUNNING_IN_CONTAINER=true

EXPOSE 37194
VOLUME ["/spt", "/config"]

ENTRYPOINT ["/app/CheckModsExtended"]
CMD ["gui", "/spt", "--host", "0.0.0.0", "--port", "37194", "--no-browser"]

# -----------------------------------------------------------------------------
# Stage 2: CI packaging target (reuses pre-built Native AOT release binaries)
# -----------------------------------------------------------------------------
FROM runtime-base AS ci-package
ARG TARGETARCH
COPY publish/docker/${TARGETARCH}/ /app/
RUN chmod +x /app/CheckModsExtended

# -----------------------------------------------------------------------------
# Stage 3: Source build stage (for standalone local `docker build .`)
# -----------------------------------------------------------------------------
FROM mcr.microsoft.com/dotnet/sdk:10.0-noble AS build
ARG TARGETARCH
ARG BUILD_VERSION=2.0.0

RUN apt-get update \
    && apt-get install -y --no-install-recommends clang zlib1g-dev \
    && rm -rf /var/lib/apt/lists/*

WORKDIR /src
COPY CheckModsExtended.slnx .editorconfig Directory.Build.props* ./
COPY LICENSE THIRD-PARTY-NOTICES.md ./
COPY src/CheckModsExtended/ ./src/CheckModsExtended/

RUN RID=$([ "$TARGETARCH" = "arm64" ] && echo "linux-arm64" || echo "linux-x64") \
    && dotnet publish src/CheckModsExtended/CheckModsExtended.csproj \
        -c Release \
        -r "$RID" \
        -p:PublishAot=true \
        -p:PublishTrimmed=true \
        -p:BuildVersion="${BUILD_VERSION}" \
        -o /out \
    && mv "/out/CheckModsExtended-${RID}" /out/CheckModsExtended \
    && rm -f "/out/CheckModsExtended-${RID}.zip" \
    && cp LICENSE THIRD-PARTY-NOTICES.md /out/

# -----------------------------------------------------------------------------
# Stage 4: Default target for local `docker build` / `docker compose`
# -----------------------------------------------------------------------------
FROM runtime-base AS final
COPY --from=build /out/ /app/
RUN chmod +x /app/CheckModsExtended
