using System;
using System.IO;
using System.Linq;
using FluentAssertions;
using Moq;
using PrintIt.Core.Linux;
using Xunit;

namespace PrintIt.Core.Tests
{
    public sealed class CupsPrintingTests
    {
        [Fact]
        public void GetInstalledPrinters_ReturnsQueueNames()
        {
            var commands = new Mock<ILinuxCommandRunner>();
            commands.Setup(x => x.Run("lpstat", "-p")).Returns("printer office is idle\nprinter warehouse is idle\n");
            new CupsPrinterService(commands.Object).GetInstalledPrinters().Should().Equal("office", "warehouse");
            commands.Setup(x => x.Run("lpstat", "-p")).Throws(new LinuxCommandException("lpstat", 1, string.Empty, "lpstat: No destinations added.\n"));
            new CupsPrinterService(commands.Object).GetInstalledPrinters().Should().BeEmpty();
        }

        [Fact]
        public void GetInstalledPrinters_SurfacesCupsErrors()
        {
            var commands = new Mock<ILinuxCommandRunner>();
            commands.Setup(x => x.Run("lpstat", "-p")).Throws(new LinuxCommandException("lpstat", 1, string.Empty, "scheduler unavailable"));
            Action list = () => new CupsPrinterService(commands.Object).GetInstalledPrinters();
            list.Should().Throw<LinuxCommandException>();
        }

        [Fact]
        public void InstallAndRemovePrinter_UseSameQueueForUri()
        {
            var commands = new Mock<ILinuxCommandRunner>();
            string[] installed = null;
            string[] removed = null;
            commands.Setup(x => x.Run("lpadmin", It.IsAny<string[]>()))
                .Callback<string, string[]>((_, args) =>
                {
                    if (args[0] == "-p") installed = args;
                    if (args[0] == "-x") removed = args;
                })
                .Returns(string.Empty);
            var service = new CupsPrinterService(commands.Object);

            service.InstallPrinter("ipp://printer.example/ipp/print");
            service.RemovePrinter("ipp://printer.example/ipp/print");

            installed.Should().NotBeNull();
            installed[1].Should().StartWith("printit-");
            installed.Skip(2).Should().Equal("-E", "-v", "ipp://printer.example/ipp/print", "-m", "everywhere");
            removed.Should().Equal("-x", installed[1]);
        }

        [Theory]
        [InlineData("file:///etc/passwd")]
        [InlineData("ipp://user:password@printer.example/ipp/print")]
        [InlineData("--bad")]
        public void PrinterInputs_RejectUnsupportedUrisAndOptions(string value)
        {
            var service = new CupsPrinterService(Mock.Of<ILinuxCommandRunner>());
            Action install = () => service.InstallPrinter(value);
            Action remove = () => service.RemovePrinter(value);
            install.Should().Throw<ArgumentException>();
            remove.Should().Throw<ArgumentException>();
        }

        [Fact]
        public void PrintPdf_PreservesJobOptionsAndExpandsOpenRanges()
        {
            var commands = new Mock<ILinuxCommandRunner>();
            commands.Setup(x => x.Run("pdfinfo", It.IsAny<string[]>()))
                .Returns("Pages:          5\n");
            string[] printArgs = null;
            commands.Setup(x => x.Run("lp", It.IsAny<string[]>()))
                .Callback<string, string[]>((_, args) =>
                {
                    File.Exists(args.Last()).Should().BeTrue();
                    printArgs = args;
                })
                .Returns(string.Empty);
            var service = new CupsPrintService(commands.Object);

            service.Print(new MemoryStream(new byte[] { 1 }), "application/pdf", "office", "2-", "my document", true);

            printArgs.Take(printArgs.Length - 1).Should().Equal("-d", "office", "-t", "my document", "-o", "sides=two-sided-long-edge", "-o", "page-ranges=2,3,4,5");
            File.Exists(printArgs.Last()).Should().BeFalse();
        }

        [Fact]
        public void PrintDocx_ConvertsToPdfBeforeSubmitting()
        {
            var commands = new Mock<ILinuxCommandRunner>();
            commands.Setup(x => x.Run("libreoffice", It.IsAny<string[]>()))
                .Callback<string, string[]>((_, args) => File.WriteAllText(Path.Combine(args[5], "document.pdf"), "pdf"))
                .Returns(string.Empty);
            commands.Setup(x => x.Run("pdfinfo", It.IsAny<string[]>())).Returns("Pages: 1\n");
            string submittedFile = null;
            commands.Setup(x => x.Run("lp", It.IsAny<string[]>()))
                .Callback<string, string[]>((_, args) =>
                {
                    submittedFile = args.Last();
                    File.ReadAllText(submittedFile).Should().Be("pdf");
                })
                .Returns(string.Empty);

            new CupsPrintService(commands.Object).Print(new MemoryStream(new byte[] { 1 }), "application/vnd.openxmlformats-officedocument.wordprocessingml.document", "office");

            submittedFile.Should().EndWith("document.pdf");
            File.Exists(submittedFile).Should().BeFalse();
        }

        [Fact]
        public void PrintImage_SubmitsImageToCups()
        {
            var commands = new Mock<ILinuxCommandRunner>();
            string submittedFile = null;
            commands.Setup(x => x.Run("lp", It.IsAny<string[]>()))
                .Callback<string, string[]>((_, args) =>
                {
                    submittedFile = args.Last();
                    File.Exists(submittedFile).Should().BeTrue();
                })
                .Returns(string.Empty);
            new CupsPrintService(commands.Object).Print(new MemoryStream(new byte[] { 1 }), "image/png", "office");
            submittedFile.Should().EndWith(".png");
            File.Exists(submittedFile).Should().BeFalse();
        }

        [Fact]
        public void PrintPdf_PreservesRepeatedAndReorderedPages()
        {
            var commands = new Mock<ILinuxCommandRunner>();
            commands.Setup(x => x.Run("pdfinfo", It.IsAny<string[]>())).Returns("Pages: 3\n");
            string[] selectedPages = null;
            commands.Setup(x => x.Run("pdfunite", It.IsAny<string[]>()))
                .Callback<string, string[]>((_, args) =>
                {
                    selectedPages = args;
                    File.WriteAllText(args.Last(), "selected");
                })
                .Returns(string.Empty);
            string[] printArgs = null;
            commands.Setup(x => x.Run("lp", It.IsAny<string[]>()))
                .Callback<string, string[]>((_, args) => printArgs = args)
                .Returns(string.Empty);

            new CupsPrintService(commands.Object).Print(new MemoryStream(new byte[] { 1 }), "application/pdf", "office", "3,1,1");

            selectedPages.Select(Path.GetFileName).Should().Equal("page-3.pdf", "page-1.pdf", "page-1.pdf", "selected.pdf");
            printArgs.Take(printArgs.Length - 1).Should().Equal("-d", "office");
            printArgs.Last().Should().EndWith("selected.pdf");
            commands.Verify(x => x.Run("pdfseparate", It.IsAny<string[]>()), Times.Exactly(2));
        }

        [Fact]
        public void PrintImage_ConvertsToPdfForRepeatedPages()
        {
            var commands = new Mock<ILinuxCommandRunner>();
            commands.Setup(x => x.Run("pdfunite", It.IsAny<string[]>()))
                .Callback<string, string[]>((_, args) => File.WriteAllText(args.Last(), "selected"))
                .Returns(string.Empty);

            new CupsPrintService(commands.Object).Print(new MemoryStream(new byte[] { 1 }), "image/png", "office", "1,1");

            commands.Verify(x => x.Run("img2pdf", It.IsAny<string[]>()), Times.Once);
            commands.Verify(x => x.Run("pdfunite", It.IsAny<string[]>()), Times.Once);
            commands.Verify(x => x.Run("lp", It.IsAny<string[]>()), Times.Once);
        }

        [Fact]
        public void PrintPdf_DoesNotSubmitInvalidPdf()
        {
            var commands = new Mock<ILinuxCommandRunner>();
            commands.Setup(x => x.Run("pdfinfo", It.IsAny<string[]>()))
                .Throws(new LinuxCommandException("pdfinfo", 1, string.Empty, "invalid PDF"));
            Action print = () => new CupsPrintService(commands.Object).Print(Stream.Null, "application/pdf", "office");
            print.Should().Throw<LinuxCommandException>();
            commands.Verify(x => x.Run("lp", It.IsAny<string[]>()), Times.Never);
        }

        [Fact]
        public void Print_RejectsUnsupportedTypeWithoutSubmitting()
        {
            var commands = new Mock<ILinuxCommandRunner>(MockBehavior.Strict);
            Action print = () => new CupsPrintService(commands.Object).Print(Stream.Null, "text/plain", "office");
            print.Should().Throw<ArgumentException>();
        }
    }
}
