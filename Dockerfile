# 國圖書目是另一個只有資料的映像檔，每月更新一次。放在程式層之前，平常改程式就不必重傳。
ARG NCL_IMAGE
FROM ${NCL_IMAGE} AS ncl

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Directory.Build.props ./
COPY src/Fuguruma.Core/Fuguruma.Core.csproj src/Fuguruma.Core/
COPY src/Fuguruma.Api/Fuguruma.Api.csproj src/Fuguruma.Api/
RUN dotnet restore src/Fuguruma.Api/Fuguruma.Api.csproj
COPY src/ src/
RUN dotnet publish src/Fuguruma.Api/Fuguruma.Api.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled
# 映像檔是公開的，散布時要標示資料來源
LABEL org.opencontainers.image.description="含國家圖書館「臺灣出版新書預告書訊」，依政府資料開放授權條款第 1 版使用，https://data.gov.tw/dataset/6730"
COPY --from=ncl /ncl.db /data/ncl.db
WORKDIR /app
COPY --from=build /app .
ARG APP_VERSION=
ENV APP_VERSION=${APP_VERSION}
EXPOSE 8080
ENTRYPOINT ["dotnet", "Fuguruma.Api.dll"]
