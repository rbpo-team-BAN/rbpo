# Образ сервера ConfigRelease.
# SDK и runtime закреплены по версии и digest официального MCR, как в учебной основе S08.
FROM mcr.microsoft.com/dotnet/sdk:10.0.401@sha256:e70cdb7f80b0348f5cb85f19a8f670fca061f033d57eed12fa003d58b0e06317 AS build
WORKDIR /source

# Сначала только проект и lock-файл: пакеты берутся ровно те, что записаны в packages.lock.json.
COPY global.json NuGet.Config Directory.Build.props ./
COPY src/ConfigRelease.Api/ConfigRelease.Api.csproj src/ConfigRelease.Api/packages.lock.json src/ConfigRelease.Api/
RUN dotnet restore src/ConfigRelease.Api/ConfigRelease.Api.csproj --locked-mode --configfile NuGet.Config

COPY src/ConfigRelease.Api/ src/ConfigRelease.Api/
RUN dotnet publish src/ConfigRelease.Api/ConfigRelease.Api.csproj --configuration Release --no-restore --output /app -p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0.16@sha256:e4f02c02f087efd118ac2d279306df7ef2c686945dd9e42e53a5666564830cd7 AS runtime
RUN apt-get update \
    && apt-get install -y --only-upgrade --no-install-recommends libc6 libc-bin \
    && rm -rf /var/lib/apt/lists/*
ARG BUILD_REVISION=unrecorded
LABEL org.opencontainers.image.title="configrelease" \
      org.opencontainers.image.revision="$BUILD_REVISION"
WORKDIR /app
COPY --from=build /app ./

# База и файл учебных токенов лежат в /app/data. Каталог принадлежит пользователю app, а не root.
RUN mkdir /app/data && chown "$APP_UID" /app/data
USER $APP_UID
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
VOLUME /app/data
ENTRYPOINT ["dotnet", "ConfigRelease.Api.dll"]
