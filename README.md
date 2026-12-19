# print-it

HTTP service for printing PDF, DOCX and image files. The web host runs on
Windows and on Linux using CUPS and IPP printers.

> Note: This repository differs from the upstream repo in a few key ways.
 * The route paths for the service now start with api/
 * The app is hosted as a web application rather than a Windows service
 * Supports multiple file types (.pdf, .docx, images)

## Linux container

The Linux image includes CUPS, PDF filters and LibreOffice. It supports
driverless IPP Everywhere printers reachable from the container over `ipp://`
or `ipps://`. Windows printer shares and Windows printer drivers are not
supported on Linux.

Build locally with `docker build -t printit .`. Once the container workflow has
published a public package, the image can also be pulled as
`ghcr.io/dgwaldo/print-it:latest`.

In Portainer, deploy a stack like this (replace the image with `printit` if
using a locally built image):

```yaml
services:
  printit:
    image: ghcr.io/dgwaldo/print-it:latest
    ports:
      - "8080:8080"
    environment:
      AllowedCors: "https://your-web-app.example"
      # JwtTokenKey: supply through your secret management system
    volumes:
      - printit-cups-config:/etc/cups
      - printit-cups-spool:/var/spool/cups
    restart: unless-stopped
volumes:
  printit-cups-config:
  printit-cups-spool:
```

The volumes preserve installed queues and pending jobs across container
recreation. Stop the container gracefully: CUPS periodically writes queue
changes, so an abrupt termination can lose recent changes. Protect the volumes
because spool files can contain document contents.
The container must be able to resolve and reach each printer. This image runs
the CUPS scheduler as root and the web application as an unprivileged user.

**Secure the API:** without `JwtTokenKey`, the existing API accepts requests
without authentication, including printer management and print submissions.
Keep it on a trusted network and protect it with authentication and TLS at a
reverse proxy, or configure the existing JWT authentication (whose issuer and
audience are currently `https://ams.agmotion.com`). Do not expose port 8080
directly to the internet. RabbitMQ settings can be supplied as
`RabbitMqSettings__Host`, `RabbitMqSettings__Username`, and
`RabbitMqSettings__Password`. Configuration uses standard .NET environment
variables; keep passwords and tokens out of source control.

Register a printer using its IPP Everywhere URI, for example:

```sh
curl -X POST --get --data-urlencode "printerPath=ipp://printer.example/ipp/print" \
  http://localhost:8080/api/printers/install
curl http://localhost:8080/api/printers/list
curl -X POST -F "File=@document.pdf;type=application/pdf" \
  -F "PrinterPath=ipp://printer.example/ipp/print" \
  -F "PageRange=1-3" -F "Duplex=true" http://localhost:8080/api/print
```

Install returns after CUPS has configured the printer. List returns CUPS queue
names; both the original IPP URI and the returned queue name can be used to
print or uninstall. Use the `printerPath` query parameter with
`DELETE /api/printers/uninstall` to remove a queue. Printer URIs containing
credentials are not accepted. The API reports successful *submission* to
CUPS, not confirmed physical output. CUPS and the printer determine support
for duplex, paper handling and image formats. Linux accepts PDF, DOCX, JPEG,
PNG, GIF, BMP and TIFF; DOCX formatting may differ from Windows because
LibreOffice performs the conversion.

GitHub Actions builds and smoke-tests the image on pull requests and publishes
`latest` from `develop` and version tags from `v*` tags. The first published
package may need its visibility set to public in GitHub Packages before
anonymous pulls work.

## Windows usage
Build and publish `PrintIt.WebHost`, or download the Windows web host archive
from a GitHub release. The archive is a self-contained Windows x64 web app,
not a Windows service.

> Note: A few things to beware of:
A user profile is needed to register printers. 
If you host this application in IIS, set the app pool to 'No Managed Code' and set Load User Profile = True
If you host the API on Server Core, don't forget to install printer support.
`Install-WindowsFeature Print-Services`

## Service Routes

#### [GET] api/printers/list

List all available printers on the system.

#### [POST] api/printers/install?printerPath=\\\\REMOTE_PC_NAME\\PRINTER-NAME

Install the network printer with the UNC-path `\\REMOTE_PC_NAME\PRINTER-NAME`. 

#### [POST] api/print

To print to a given printer, post a multipart form to this end-point with the following fields:

Field Name   | Required           | Content
------------ | ------------------ | ---------
File         | :heavy_check_mark: | The file to print, with its content type
PrinterPath  | :heavy_check_mark: | Windows printer name, or Linux IPP URI/CUPS queue name
PageRange    |                    | An optional page range string (f.e. "1-5", "1, 3", "1, 4-8", "2-", "-5")
Duplex       |                    | `true` for two-sided, long-edge printing when supported

## PDFium

This project uses the [PDFium library](https://pdfium.googlesource.com/) for rendering the PDF file which is licensed under Apache 2.0, see [LICENSE](pdfium-binary/LICENSE).

The version included in this repository under the folder `pdfium-binary` was taken from https://github.com/bblanchon/pdfium-binaries/releases/tag/chromium/4194.
