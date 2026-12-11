FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /workspace

COPY src/PsvPrint.Protocol/PsvPrint.Protocol.csproj src/PsvPrint.Protocol/
COPY src/PsvPrint.Relay/PsvPrint.Relay.csproj src/PsvPrint.Relay/
RUN dotnet restore src/PsvPrint.Relay/PsvPrint.Relay.csproj

COPY src/PsvPrint.Protocol/ src/PsvPrint.Protocol/
COPY src/PsvPrint.Relay/ src/PsvPrint.Relay/
RUN dotnet publish src/PsvPrint.Relay/PsvPrint.Relay.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app/publish .
ENV ASPNETCORE_URLS=https://+:8443
ENV ASPNETCORE_Kestrel__Certificates__Default__Path=/https/relay.pfx
EXPOSE 8443
ENTRYPOINT ["dotnet", "PsvPrint.Relay.dll"]
