using System;
using System.IO;
using System.Linq;
using CyLR;
using CyLR.upload;
using Xunit;

namespace CyLRTests
{
    public sealed class TestConfigOptions : IDisposable
    {
        private const string Sftp = "option\t-s\tone.example.com\noption\t-u\tuser\noption\t-p\ta%PATH%\tb \n";
        private readonly TempFolder folder = new TempFolder();

        public void Dispose()
        {
            folder.Dispose();
        }

        [Fact]
        public void TestBundledOptions()
        {
            var args = new Arguments(new string[0], "# option\t-s\tcomment\r\nglob\t/a/**\r\nOption\t--usnjrnl\r\n" + Sftp);
            Assert.True(args.Usnjrnl);
            Assert.True(args.UseSftp);
            Assert.Equal("one.example.com", args.SFTPServer);
            Assert.Equal("a%PATH%\tb ", args.UserPassword);
        }

        [Fact]
        public void TestPathFileReplacesBundledOptions()
        {
            var args = new Arguments(new[] { "-c", folder.Write("c.txt", "option\t--max-size\t1\n") }, Sftp);
            Assert.Equal(1 << 20, args.MaxFileSize);
            Assert.False(args.UseSftp);
        }

        [Fact]
        public void TestCommandLineOverrides()
        {
            var args = new Arguments(new[] { "-u", "other", "--max-size", "3" }, Sftp + "option\t--max-size\t2\n");
            Assert.Equal("other", args.UserName);
            Assert.Equal(3 << 20, args.MaxFileSize);
            Assert.Equal("one.example.com", args.SFTPServer);
        }

        [Fact]
        public void TestCredentialsStayWithTheirServer()
        {
            Assert.Throws<ArgumentException>(() => new Arguments(new[] { "-s", "two.example.com" }, Sftp));

            var args = new Arguments(new[] { "--s3-bucket", "b" }, Sftp + "option\t--s3-access-key\ta\noption\t--s3-secret-key\tb\noption\t-zl\t9\n");
            Assert.False(args.UseSftp);
            Assert.Null(args.S3SecretKey);
            Assert.Equal("9", args.ZipLevel);
        }

        [Fact]
        public void TestEnvironmentVariables()
        {
            Environment.SetEnvironmentVariable("CILR_TEST_HOST", "pc1");
            Assert.Equal("pc1.tar", new Arguments(new string[0], "option\t-of\t%CILR_TEST_HOST%.tar").OutputFileName);
        }

        [Theory]
        [InlineData("option\t-c\ta")]
        [InlineData("option\t--bundle\ta")]
        [InlineData("option\t--unknown\ta")]
        [InlineData("option\t-p")]
        [InlineData("option\t--usnjrnl\tyes")]
        [InlineData("option\t--max-size\tsecret1x")]
        [InlineData("option -p secret1")]
        [InlineData("option\t-p secret1")]
        [InlineData("option")]
        public void TestInvalidOptions(string line)
        {
            var e = Assert.Throws<ArgumentException>(() => new Arguments(new string[0], line));
            Assert.DoesNotContain("secret1 ", e.Message + " ");
            Assert.True(new Arguments(new[] { "--help" }, line).HelpRequested);
        }

        [Fact]
        public void TestAllOptionsAreSupported()
        {
            var help = new Arguments(new[] { "--help" }).GetHelp(null);
            var names = help.Split('\n').Select(line => line.TrimEnd('\r')).Where(line => line.StartsWith('-')).ToList();
            Assert.Contains("--s3-bucket", names);
            Assert.Equal(new[] { "--bundle", "-c", "-d" },
                names.Where(name => !ConfigOptions.IsAllowed(name)).OrderBy(name => name, StringComparer.Ordinal));
        }

        [Fact]
        public void TestEmbeddedFiles()
        {
            var key = Path.Combine(AppContext.BaseDirectory, "missing");
            Assert.Throws<ArgumentException>(() => new Arguments(new string[0], $"option\t-s\ta\noption\t-u\tb\noption\t-k\t{key}"));

            var file = folder.Write("key", "key content");
            var password = folder.Write("password", "pass\tword\nrest");
            var text = ConfigOptions.Embed($"glob\t/a\noption\t-k\t{file}\noption\t-kc\t{file}\noption\t-pf\t{password}\noption\t-s\ta\noption\t-u\tb", out var hasSecrets);
            Assert.True(hasSecrets);
            Assert.StartsWith("glob\t/a\n", text);
            Assert.DoesNotContain(folder.Path, text);
            Assert.Equal(text, ConfigOptions.Embed(text, out _));

            File.Delete(file);
            var args = new Arguments(new string[0], text);
            Assert.Equal("pass\tword", args.UserPassword);
            using (var reader = new StreamReader(ConfigOptions.Open(args.SshKeyPath))) Assert.Equal("key content", reader.ReadToEnd());

            ConfigOptions.Embed("option\t-s\ta", out hasSecrets);
            Assert.False(hasSecrets);
        }

        [Fact]
        public void TestBundling()
        {
            var config = folder.Write("c.txt", "option\t-s\ta\noption\t-u\tb\n");
            new Arguments(new[] { "-c", config, "--bundle", "out" });
            Assert.Throws<ArgumentException>(() => new Arguments(new[] { "-c", config }));
            Assert.Throws<ArgumentException>(() => new Arguments(new[] { "-c", config, "--bundle", "out", "--usnjrnl" }));
            Assert.Throws<ArgumentException>(() => new Arguments(new[] { "-c", folder.Write("d.txt", "option\t-zl\t10"), "--bundle", "out" }));
        }
    }
}
