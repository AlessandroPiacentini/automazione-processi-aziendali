# GECO.Corso — immagine della web app. Si costruisce dalla radice del progetto:
#   docker build -t corso-web .
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY GECO.Corso.slnx ./
COPY src/GECO.Corso.Domain/*.csproj src/GECO.Corso.Domain/
COPY src/GECO.Corso.Import/*.csproj src/GECO.Corso.Import/
COPY src/GECO.Corso.Infrastructure/*.csproj src/GECO.Corso.Infrastructure/
COPY src/GECO.Corso.Web/*.csproj src/GECO.Corso.Web/
RUN dotnet restore src/GECO.Corso.Web/GECO.Corso.Web.csproj
COPY src/GECO.Corso.Domain/ src/GECO.Corso.Domain/
COPY src/GECO.Corso.Import/ src/GECO.Corso.Import/
COPY src/GECO.Corso.Infrastructure/ src/GECO.Corso.Infrastructure/
COPY src/GECO.Corso.Web/ src/GECO.Corso.Web/
# Niente --no-restore: i file del framework Blazor (blazor.web.js) entrano nella pubblicazione solo se il ripristino
# avviene con i sorgenti presenti. Con il ripristino fatto prima, solo dai .csproj, mancavano e le pagine admin restavano statiche.
RUN dotnet publish src/GECO.Corso.Web/GECO.Corso.Web.csproj -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
# ffmpeg: il server converte in HLS i video caricati dal pannello admin
RUN apt-get update && apt-get install -y --no-install-recommends curl ffmpeg && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /app .
# Cartelle scrivibili dall'utente non root dell'immagine ($APP_UID = 1654)
RUN mkdir -p /app/data /app/logs /app/data-protection-keys && chown -R $APP_UID /app/data /app/logs /app/data-protection-keys
USER $APP_UID
ENV ASPNETCORE_HTTP_PORTS=8080 \
    ASPNETCORE_FORWARDEDHEADERS_ENABLED=true
EXPOSE 8080
ENTRYPOINT ["dotnet", "GECO.Corso.Web.dll"]
