# Build: docker build --build-arg PROJECT=ClaimsPlatform.Api -t claims-api .
#        docker build --build-arg PROJECT=ClaimsPlatform.NotificationService -t claims-notifications .
#        docker build --build-arg PROJECT=ClaimsPlatform.AnalyticsService -t claims-analytics .
FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
ARG PROJECT=ClaimsPlatform.Api
WORKDIR /src
COPY . .
RUN dotnet publish src/${PROJECT}/${PROJECT}.csproj -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:9.0
ARG PROJECT=ClaimsPlatform.Api
ENV APP_DLL=${PROJECT}.dll
WORKDIR /app
COPY --from=build /app .
USER app
ENTRYPOINT ["sh", "-c", "dotnet $APP_DLL"]
