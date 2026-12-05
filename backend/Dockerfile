FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY global.json ./
COPY src/HelpDesk.Api/HelpDesk.Api.csproj src/HelpDesk.Api/
RUN dotnet restore src/HelpDesk.Api/HelpDesk.Api.csproj
COPY src/HelpDesk.Api/ src/HelpDesk.Api/
RUN dotnet publish src/HelpDesk.Api/HelpDesk.Api.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
ARG BUILD_NUMBER=local
ENV ASPNETCORE_URLS=http://+:8080
ENV Build__Number=${BUILD_NUMBER}
COPY --from=build /app/publish .
RUN mkdir -p /app/uploads && chown "$APP_UID" /app/uploads
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "HelpDesk.Api.dll"]