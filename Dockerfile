FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /app

COPY *.csproj ./
RUN dotnet restore

COPY . ./
RUN dotnet publish -c Release -o /out

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /out .
# 預先建立 DataProtection Key 目錄，掛載 volume 時沿用此目錄權限
# 交給映像內建的非 root 使用者 app（$APP_UID = 1654）：全新的具名 volume 首次掛載時會複製這個擁有者；
# 但既有 volume 內的檔案仍屬 root，從舊版升級時需先以 root 一次性 chown -R 1654:1654 /app/keys，否則無法寫入新金鑰
RUN mkdir -p /app/keys && chown $APP_UID:$APP_UID /app/keys
# 店家實際營運地為台灣，容器預設 UTC 會導致 ToLocalTime()／DateTime.Today 等日期判斷偏差
ENV TZ=Asia/Taipei

# 以非 root 執行，網站程式被攻破時無法取得容器內的 root 權限；網站聽 8080（非特權埠），不需要 root
USER $APP_UID

ENTRYPOINT ["dotnet", "ManTingEats.dll"]
