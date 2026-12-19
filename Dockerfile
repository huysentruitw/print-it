FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY . .
RUN dotnet publish src/PrintIt.WebHost/PrintIt.WebHost.csproj -c Release -o /app --no-self-contained

FROM mcr.microsoft.com/dotnet/aspnet:10.0
USER root
RUN apt-get update \
    && DEBIAN_FRONTEND=noninteractive apt-get install -y --no-install-recommends \
       cups cups-client cups-filters libreoffice-writer poppler-utils img2pdf gosu \
    && rm -rf /var/lib/apt/lists/* \
    && usermod -a -G lpadmin app
WORKDIR /app
COPY --from=build /app .
COPY docker/entrypoint.sh /entrypoint.sh
RUN sed -i 's/\r$//' /entrypoint.sh && chmod 755 /entrypoint.sh
ENV ASPNETCORE_URLS=http://+:8080 \
    Serilog__WriteTo__0__Args__restrictedToMinimumLevel=Information \
    Serilog__WriteTo__1__Args__path=/tmp/printit-api.txt
EXPOSE 8080
ENTRYPOINT ["/entrypoint.sh"]
