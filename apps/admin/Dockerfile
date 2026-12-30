FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src
ARG CHANNEL=stable

COPY Directory.Build.props Directory.Packages.props ./
COPY apps/admin/MostaqlK.Web.slnx apps/admin/MostaqlK.Web.slnx
COPY packages/MostaqlK.Types/MostaqlK.Types.csproj packages/MostaqlK.Types/
COPY packages/MostaqlK.Foundation/MostaqlK.Foundation.csproj packages/MostaqlK.Foundation/
COPY capabilities/MostaqlK.Capabilities/MostaqlK.Capabilities.csproj capabilities/MostaqlK.Capabilities/
COPY runtime/MostaqlK.Runtime/MostaqlK.Runtime.csproj runtime/MostaqlK.Runtime/
COPY sources/MostaqlK.Sources.Mostaql/MostaqlK.Sources.Mostaql.csproj sources/MostaqlK.Sources.Mostaql/
COPY sources/MostaqlK.Sources.Nafezly/MostaqlK.Sources.Nafezly.csproj sources/MostaqlK.Sources.Nafezly/
COPY sources/MostaqlK.Sources.Upwork/MostaqlK.Sources.Upwork.csproj sources/MostaqlK.Sources.Upwork/
COPY sources/MostaqlK.Sources.Elharefa/MostaqlK.Sources.Elharefa.csproj sources/MostaqlK.Sources.Elharefa/
COPY apps/admin/src/MostaqlK.Admin/MostaqlK.Admin.csproj apps/admin/src/MostaqlK.Admin/
RUN dotnet restore apps/admin/src/MostaqlK.Admin/MostaqlK.Admin.csproj

COPY packages/ packages/
COPY capabilities/ capabilities/
COPY runtime/ runtime/
COPY sources/ sources/
COPY apps/admin/src/MostaqlK.Admin/ apps/admin/src/MostaqlK.Admin/
RUN dotnet publish apps/admin/src/MostaqlK.Admin/MostaqlK.Admin.csproj \
    -c Release \
    --no-restore \
    -r linux-x64 \
    --self-contained false \
    -o /app \
    /p:UseAppHost=false \
    /p:Channel=$(CHANNEL)

FROM mcr.microsoft.com/dotnet/aspnet:11.0 AS final
WORKDIR /app
ARG CHANNEL=stable

# DuckDB's native library is linked against libstdc++ and requires GLIBCXX_3.4.22 or newer; without it
# the projection fails to load at startup, before any endpoint exists, so the container never becomes
# healthy. Installing it explicitly keeps the image honest about the dependency it actually needs.
RUN apt-get update \
    && apt-get install -y --no-install-recommends libstdc++6 \
    && rm -rf /var/lib/apt/lists/* \
    && ldconfig -p | grep -q "libstdc++.so.6"

COPY --from=build /app ./

# Railway mounts its volume over /data at runtime, which resets ownership to root unless the
# platform is told which uid the image runs as; 1000 is the `app` user in the aspnet image.
ENV RAILWAY_RUN_UID=1000 \
    MOSTAQLK_CHANNEL=${CHANNEL}
RUN mkdir -p /data && chown -R app:app /data
USER app
ENV ASPNETCORE_ENVIRONMENT=Production \
    ASPNETCORE_URLS=http://0.0.0.0:8080 \
    PORT=8080 \
    Admin__DataRoot=/data \
    DOTNET_RUNNING_IN_CONTAINER=true \
    DOTNET_gcServer=0 \
    DOTNET_GCConserveMemory=9 \
    DOTNET_GCHeapHardLimit=0xA000000 \
    MALLOC_ARENA_MAX=2 \
    MALLOC_MMAP_THRESHOLD_=131072 \
    MALLOC_TRIM_THRESHOLD_=131072
EXPOSE 8080
VOLUME ["/data"]

ENTRYPOINT ["dotnet", "MostaqlK.Admin.dll"]
