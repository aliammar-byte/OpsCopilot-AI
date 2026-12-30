FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY src/OpsCopilot.Domain/OpsCopilot.Domain.csproj src/OpsCopilot.Domain/
COPY src/OpsCopilot.Application/OpsCopilot.Application.csproj src/OpsCopilot.Application/
COPY src/OpsCopilot.Infrastructure/OpsCopilot.Infrastructure.csproj src/OpsCopilot.Infrastructure/
COPY src/OpsCopilot.Api/OpsCopilot.Api.csproj src/OpsCopilot.Api/
RUN --mount=type=cache,target=/root/.nuget/packages dotnet restore src/OpsCopilot.Api/OpsCopilot.Api.csproj
COPY . .
RUN --mount=type=cache,target=/root/.nuget/packages dotnet publish src/OpsCopilot.Api/OpsCopilot.Api.csproj -c Release -o /app --no-self-contained --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0
RUN apt-get update && apt-get install -y --no-install-recommends fonts-dejavu-core libfontconfig1 libomp-dev \
    && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /app .
RUN mkdir -p /home/app/.aspnet/DataProtection-Keys && chown -R $APP_UID:$APP_UID /home/app/.aspnet
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "OpsCopilot.Api.dll"]
