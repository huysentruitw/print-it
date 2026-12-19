using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using PrintIt.Core.Internal;

namespace PrintIt.Core.Linux
{
    internal sealed class CupsPrintService : IPdfPrintService
    {
        private readonly ILinuxCommandRunner _commands;

        public CupsPrintService(ILinuxCommandRunner commands)
        {
            _commands = commands;
        }

        public void Print(Stream stream, string mimeType, string printerName, string pageRange = null, string printJobName = null, bool duplex = false)
        {
            if (stream == null)
                throw new ArgumentNullException(nameof(stream));

            string extension = mimeType switch
            {
                "application/pdf" => ".pdf",
                "application/vnd.openxmlformats-officedocument.wordprocessingml.document" => ".docx",
                "image/jpeg" => ".jpg",
                "image/png" => ".png",
                "image/gif" => ".gif",
                "image/bmp" => ".bmp",
                "image/tiff" => ".tiff",
                _ => throw new ArgumentException($"Unsupported file type: {mimeType}", nameof(mimeType)),
            };

            string queue = CupsPrinterService.ResolveQueue(printerName);
            string directory = Path.Combine(Path.GetTempPath(), "printit-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                string path = Path.Combine(directory, "document" + extension);
                using (var file = File.Create(path))
                    stream.CopyTo(file);

                if (extension == ".docx")
                {
                    string profile = new Uri(Path.Combine(directory, "profile")).AbsoluteUri;
                    _commands.Run("libreoffice", $"-env:UserInstallation={profile}", "--headless", "--convert-to", "pdf", "--outdir", directory, path);
                    path = Path.Combine(directory, "document.pdf");
                    if (!File.Exists(path))
                        throw new InvalidOperationException("LibreOffice did not produce a PDF.");
                    extension = ".pdf";
                }

                int pageCount = extension == ".pdf" ? GetPageCount(path) : 1;
                var args = new List<string> { "-d", queue };
                if (!string.IsNullOrEmpty(printJobName))
                    args.AddRange(new[] { "-t", printJobName });
                if (duplex)
                    args.AddRange(new[] { "-o", "sides=two-sided-long-edge" });
                if (!string.IsNullOrWhiteSpace(pageRange))
                {
                    int[] pages = PageRangeStringParser.Parse(pageRange, pageCount);
                    if (pages.Length == 0)
                        throw new ArgumentException("Page range must select at least one page.", nameof(pageRange));
                    if (pages.Zip(pages.Skip(1), (first, second) => first < second).All(ordered => ordered))
                    {
                        args.AddRange(new[] { "-o", "page-ranges=" + string.Join(",", pages) });
                    }
                    else
                    {
                        if (extension != ".pdf")
                        {
                            string imagePdf = Path.Combine(directory, "image.pdf");
                            _commands.Run("img2pdf", "--output", imagePdf, path);
                            path = imagePdf;
                        }

                        path = SelectPages(path, directory, pages);
                    }
                }

                args.Add(path);
                _commands.Run("lp", args.ToArray());
            }
            finally
            {
                Directory.Delete(directory, recursive: true);
            }
        }

        private string SelectPages(string path, string directory, int[] pages)
        {
            string pattern = Path.Combine(directory, "page-%d.pdf");
            foreach (int page in pages.Distinct())
            {
                string number = page.ToString(CultureInfo.InvariantCulture);
                _commands.Run("pdfseparate", "-f", number, "-l", number, path, pattern);
            }

            string output = Path.Combine(directory, "selected.pdf");
            string[] arguments = pages.Select(page => Path.Combine(directory, $"page-{page.ToString(CultureInfo.InvariantCulture)}.pdf"))
                .Concat(new[] { output })
                .ToArray();
            _commands.Run("pdfunite", arguments);
            if (!File.Exists(output))
                throw new InvalidOperationException("PDF page selection did not produce a document.");
            return output;
        }

        private int GetPageCount(string path)
        {
            string output = _commands.Run("pdfinfo", path);
            string pageLine = output.Split('\n').FirstOrDefault(line => line.StartsWith("Pages:", StringComparison.Ordinal));
            if (pageLine == null || !int.TryParse(pageLine.Substring("Pages:".Length).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int pageCount) || pageCount < 1)
                throw new InvalidOperationException("Could not determine the PDF page count.");
            return pageCount;
        }
    }
}
