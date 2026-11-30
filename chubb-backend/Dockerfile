# Build: docker build --build-arg PROJECT=Chubb.Api -t chubb-api .
#        docker build --build-arg PROJECT=Chubb.NotificationService -t chubb-notifications .
#        docker build --build-arg PROJECT=Chubb.AnalyticsService -t chubb-analytics .
FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
ARG PROJECT=Chubb.Api
WORKDIR /src
COPY . .
RUN dotnet publish src/${PROJECT}/${PROJECT}.csproj -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:9.0
ARG PROJECT=Chubb.Api
ENV APP_DLL=${PROJECT}.dll
WORKDIR /app
COPY --from=build /app .
USER app
ENTRYPOINT ["sh", "-c", "dotnet $APP_DLL"]
