# SPEC-004 — backend image for the local container stack.
# Two things ship from this file: the API runtime image, and a `migrate` image that runs
# EF migrations as a one-shot admin process (12-factor) before the API starts. Both come
# from the same build so they can never disagree about which migrations exist.

# The image major must equal the TargetFramework major (net11.0, docs/project/tech-stack.md).
# The build-time OpenAPI generator (Microsoft.Extensions.ApiDescription.Server) RUNS the API on
# the SDK image's runtime, and the runtime image below has to carry the framework the app was
# built for — a newer major has neither, and the publish fails with "You must install or update
# .NET" (release v0.1.0, run 35649150975). Renovate therefore holds both images at 11.x
# (renovate.json); the next major moves together with the TargetFramework, by hand.
FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src

# Restore first, with only the files that affect it, so editing code does not invalidate
# the (slow) restore layer. Central Package Management means the props files are inputs.
COPY Directory.Build.props Directory.Packages.props StoreIt.sln dotnet-tools.json ./
COPY src/StoreIt.Api/StoreIt.Api.csproj src/StoreIt.Api/
COPY src/StoreIt.Application/StoreIt.Application.csproj src/StoreIt.Application/
COPY src/StoreIt.Domain/StoreIt.Domain.csproj src/StoreIt.Domain/
COPY src/StoreIt.Infrastructure/StoreIt.Infrastructure.csproj src/StoreIt.Infrastructure/
RUN dotnet restore src/StoreIt.Api/StoreIt.Api.csproj

COPY src/ src/
# SPEC-009 D1: the release workflow passes the tag and commit; a build without them (CI job 1c,
# a local `docker build`) is a development build and the API reports `dev`. The stamp lands in
# the assembly's informational version ("<tag>+<sha>"), read by AboutInformation.
# The two ARGs are unset before MSBuild runs: Docker exposes build args as environment
# variables, and MSBuild treats every environment variable as a property — a `VERSION` of
# "v0.3.0" would become `$(Version)` and fail every project with NETSDK1018 (not a NuGet version).
ARG VERSION=dev
ARG REVISION=
RUN stamp="${VERSION}${REVISION:++$REVISION}" && unset VERSION REVISION \
    && dotnet publish src/StoreIt.Api/StoreIt.Api.csproj \
        --configuration Release --no-restore --output /app \
        -p:InformationalVersion="${stamp}"
# SPEC-009 D3: the shipped NuGet packages with their licenses, derived from the publish output's
# dependency manifest and the restored package cache (no hand-maintained list). Fails the build
# when a package declares no license. The API serves the file via GET /api/v1/about.
RUN dotnet /app/StoreIt.Api.dll third-party-notices /app/StoreIt.Api.deps.json /app/third-party-notices.json

# ── migrate ───────────────────────────────────────────────────────────────────
# Runs `dotnet ef database update` and exits. Kept on the SDK image because that is
# exactly what CI does (job 1b), so local and CI apply migrations the same way.
# The connection string comes from ConnectionStrings__storeit, which
# DesignTimeDbContextFactory reads directly.
FROM build AS migrate
RUN dotnet tool restore
ENTRYPOINT ["dotnet", "ef", "database", "update", \
            "--project", "src/StoreIt.Infrastructure", \
            "--startup-project", "src/StoreIt.Api"]

# ── runtime ───────────────────────────────────────────────────────────────────
FROM mcr.microsoft.com/dotnet/aspnet:11.0 AS runtime
# One layer for both root-only steps (Sonar S7031). curl is here for the container health
# check only — compose gates the frontend on the API being healthy (AC-06), and the aspnet
# image ships no HTTP client. The user is non-root: the API needs no privileges, and
# rootless podman is a target (AC-08).
# curl stays unpinned: Debian drops superseded builds from the mirror, so an exact
# `curl=<version>` pin turns every security refresh into a broken build — and it would
# freeze the one package here that most needs patches. The base image tag is the pin.
# hadolint ignore=DL3008
RUN apt-get update \
    && apt-get install --yes --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/* \
    && useradd --create-home --uid 10001 storeit
USER storeit

WORKDIR /app
COPY --from=build /app .

# 8080 rather than 80: unprivileged ports only, so the image also runs rootless.
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080

HEALTHCHECK --interval=5s --timeout=3s --start-period=20s --retries=12 \
    CMD curl --fail --silent http://127.0.0.1:8080/health || exit 1

ENTRYPOINT ["dotnet", "StoreIt.Api.dll"]
