# B1: edge agent — chạy trong LAN shop (mini PC / Docker box ≥ 2GB RAM)
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY 12_ParkingEdge/vanan-parking-edge/VanAn.ParkingEdge.csproj 12_ParkingEdge/vanan-parking-edge/
COPY 3_CoreHub/VanAn.CoreHub.csproj 3_CoreHub/
COPY 1_Shared/ 1_Shared/
RUN dotnet restore 12_ParkingEdge/vanan-parking-edge/VanAn.ParkingEdge.csproj
COPY 3_CoreHub/ 3_CoreHub/
COPY 12_ParkingEdge/vanan-parking-edge/ 12_ParkingEdge/vanan-parking-edge/
RUN dotnet publish 12_ParkingEdge/vanan-parking-edge/VanAn.ParkingEdge.csproj -c Release -o /out --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime
WORKDIR /app
COPY --from=build /out .
ENTRYPOINT ["dotnet", "VanAn.ParkingEdge.dll"]
