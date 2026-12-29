FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Directory.Build.props ./
COPY gateway-api/src gateway-api/src
RUN dotnet publish gateway-api/src/Gateway.Api -c Release -o /publish
FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /publish .
ENTRYPOINT ["dotnet","Gateway.Api.dll"]
