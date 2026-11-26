# syntax=docker/dockerfile:1.7-labs
#
# The migrator image (DeploySetup): idempotent migrations, then exit. Its own image so that the services and the
# monolith composes build it the same way, without the publish of every service. SDK tag: see
# backend/Orchestration/Dockerfile (the Roslyn of the source generators).
FROM mcr.microsoft.com/dotnet/sdk:10.0.400 AS build
WORKDIR /src

# Restore layer
COPY --parents \
    backend/post-radio.slnx \
    **/Directory.*.props \
    backend/Orchestration/Roles.props \
    **/*.csproj \
    ./

RUN dotnet restore backend/Tools/DeploySetup/DeploySetup.csproj

COPY . .

RUN dotnet publish backend/Tools/DeploySetup/DeploySetup.csproj \
    -c Release \
    -o /app/publish \
    --no-restore \
    /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0
RUN apt-get update && \
    apt-get install -y --no-install-recommends libgssapi-krb5-2 && \
    rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /app/publish/ .

# Entrypoint runs migrations then exits
ENTRYPOINT ["sh", "-c", "exec dotnet DeploySetup.dll \"$@\"", "--"]
