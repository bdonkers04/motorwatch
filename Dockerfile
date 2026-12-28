# Builds either app: --build-arg PROJECT=MotorWatch.Service or MotorWatch.Simulator
FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
ARG PROJECT
WORKDIR /repo
COPY . .
RUN dotnet publish src/$PROJECT -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:9.0
ARG PROJECT
WORKDIR /app
COPY --from=build /app .
ENV APP_DLL=$PROJECT.dll
USER app
ENTRYPOINT ["sh", "-c", "exec dotnet $APP_DLL \"$@\"", "--"]
