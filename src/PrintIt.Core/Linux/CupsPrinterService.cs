using System;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace PrintIt.Core.Linux
{
    internal sealed class CupsPrinterService : IPrinterService
    {
        private readonly ILinuxCommandRunner _commands;

        public CupsPrinterService(ILinuxCommandRunner commands)
        {
            _commands = commands;
        }

        public string[] GetInstalledPrinters()
        {
            string output;
            try
            {
                output = _commands.Run("lpstat", "-p");
            }
            catch (LinuxCommandException exception) when (exception.ExitCode == 1 &&
                exception.StandardError.Trim() == "lpstat: No destinations added.")
            {
                return Array.Empty<string>();
            }

            return output.Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Where(line => line.StartsWith("printer ", StringComparison.Ordinal))
                .Select(line => line.Split(' ', StringSplitOptions.RemoveEmptyEntries)[1])
                .ToArray();
        }

        public void InstallPrinter(string printerPath)
        {
            Uri uri = ParsePrinterUri(printerPath);
            _commands.Run("lpadmin", "-p", QueueName(uri), "-E", "-v", uri.AbsoluteUri, "-m", "everywhere");
        }

        public void RemovePrinter(string printerPath)
        {
            _commands.Run("lpadmin", "-x", ResolveQueue(printerPath));
        }

        internal static string ResolveQueue(string printerPath)
        {
            if (Uri.TryCreate(printerPath, UriKind.Absolute, out Uri uri))
                return QueueName(ParsePrinterUri(printerPath));

            if (string.IsNullOrEmpty(printerPath) || printerPath.Length > 127 ||
                !char.IsAsciiLetterOrDigit(printerPath[0]) ||
                printerPath.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-' && c != '_' && c != '.'))
                throw new ArgumentException("Expected a CUPS queue name or IPP(S) printer URI.", nameof(printerPath));
            return printerPath;
        }

        private static Uri ParsePrinterUri(string printerPath)
        {
            if (!Uri.TryCreate(printerPath, UriKind.Absolute, out Uri uri) ||
                (uri.Scheme != "ipp" && uri.Scheme != "ipps") ||
                string.IsNullOrEmpty(uri.Host) || !string.IsNullOrEmpty(uri.UserInfo) ||
                !string.IsNullOrEmpty(uri.Fragment))
                throw new ArgumentException("Expected an IPP(S) printer URI without credentials or a fragment.", nameof(printerPath));
            return uri;
        }

        private static string QueueName(Uri uri)
        {
            byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(uri.AbsoluteUri));
            return "printit-" + Convert.ToHexString(hash).ToLowerInvariant();
        }
    }
}
