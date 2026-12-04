# B1: edge agent — chạy trong LAN shop (mini PC / Docker box ≥ 2GB RAM)
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY Directory.Packages.props Directory.Build.props global.json NuGet.Config ./
COPY 12_ParkingEdge/vanan-parking-edge/VanAn.ParkingEdge.csproj 12_ParkingEdge/vanan-parking-edge/
COPY 3_CoreHub/VanAn.CoreHub.csproj 3_CoreHub/
COPY VanAn.Accounting/VanAn.Accounting.csproj VanAn.Accounting/
COPY VanAn.Accounting/VanAn.Accounting.Analyzers/VanAn.Accounting.Analyzers.csproj VanAn.Accounting/VanAn.Accounting.Analyzers/
COPY 1_Shared/ 1_Shared/
RUN dotnet restore 12_ParkingEdge/vanan-parking-edge/VanAn.ParkingEdge.csproj
COPY 3_CoreHub/ 3_CoreHub/
COPY VanAn.Accounting/ VanAn.Accounting/
COPY 12_ParkingEdge/vanan-parking-edge/ 12_ParkingEdge/vanan-parking-edge/
RUN dotnet publish 12_ParkingEdge/vanan-parking-edge/VanAn.ParkingEdge.csproj -c Release -o /out --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime
# D2: SegmentRecorder/ClipExtractor cần ffmpeg — cài vào runtime image.
RUN apt-get update && apt-get install -y --no-install-recommends ffmpeg \
    && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /out .
ENTRYPOINT ["dotnet", "VanAn.ParkingEdge.dll"]
