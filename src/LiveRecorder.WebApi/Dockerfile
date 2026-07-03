ARG DOTNET_SDK_IMAGE=mcr.microsoft.com/dotnet/sdk:8.0-bookworm-slim
ARG DOTNET_RUNTIME_IMAGE=mcr.microsoft.com/dotnet/aspnet:8.0-bookworm-slim

FROM ${DOTNET_SDK_IMAGE} AS build
WORKDIR /src

# Proxy settings for NuGet restore (nuget.org is only reachable via the proxy
# from the build network). Declared as ARG then promoted to ENV so dotnet and
# the underlying HttpClient pick them up during restore/publish.
ARG HTTP_PROXY
ARG HTTPS_PROXY
ARG NO_PROXY
ARG http_proxy
ARG https_proxy
ARG no_proxy
ENV HTTP_PROXY=${HTTP_PROXY} \
    HTTPS_PROXY=${HTTPS_PROXY} \
    NO_PROXY=${NO_PROXY} \
    http_proxy=${http_proxy} \
    https_proxy=${https_proxy} \
    no_proxy=${no_proxy}

# Map Docker TARGETARCH to .NET RID so native dependencies (SQLite, EF Core)
# resolve to the correct platform. Framework-dependent output — apphost stays
# at /p:UseAppHost=false.
ARG TARGETARCH
RUN case "$TARGETARCH" in \
      amd64) DOTNET_RID=linux-x64 ;; \
      arm64) DOTNET_RID=linux-arm64 ;; \
      *) echo "ERROR: unknown TARGETARCH=$TARGETARCH" >&2; exit 1 ;; \
    esac ; \
    echo "Building for TARGETARCH=$TARGETARCH -> RID=$DOTNET_RID"

COPY . .

# Workaround for QEMU ARM64 emulation
ENV DOTNET_EnableWriteXorExecute=0
ENV DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1
ENV DOTNET_GCConserveMemory=9

RUN dotnet restore "src/LiveRecorder.WebApi/LiveRecorder.WebApi.csproj" -p:RestoreUseStaticGraphEvaluation=true --disable-parallel || \
    dotnet restore "src/LiveRecorder.WebApi/LiveRecorder.WebApi.csproj" -p:RestoreUseStaticGraphEvaluation=true --disable-parallel || \
    dotnet restore "src/LiveRecorder.WebApi/LiveRecorder.WebApi.csproj" -p:RestoreUseStaticGraphEvaluation=true --disable-parallel
RUN dotnet publish "src/LiveRecorder.WebApi/LiveRecorder.WebApi.csproj" -c Release -o /app/publish -r $DOTNET_RID /p:UseAppHost=false /p:DebugType=None /p:DebugSymbols=false /maxcpucount:1

FROM ${DOTNET_RUNTIME_IMAGE} AS runtime

RUN sed -i 's|deb.debian.org|mirrors.tuna.tsinghua.edu.cn|g' /etc/apt/sources.list.d/debian.sources \
    && apt-get update -o Acquire::ForceIPv4=true -o Acquire::Retries=5 \
    && apt-get install -o Acquire::ForceIPv4=true -o Acquire::Retries=5 -y --no-install-recommends ffmpeg nodejs ca-certificates curl jq \
    && rm -rf /var/lib/apt/lists/*

WORKDIR /app

ENV ASPNETCORE_URLS=http://+:8080
ENV ASPNETCORE_ENVIRONMENT=Production
ENV ConnectionStrings__DefaultConnection=Host=postgres;Port=5432;Database=live_recorder;Username=postgres;Password=postgres

COPY --from=build /app/publish ./

RUN mkdir -p /app/data /app/records

VOLUME ["/app/data", "/app/records"]
EXPOSE 8080

ENTRYPOINT ["dotnet", "LiveRecorder.WebApi.dll"]
