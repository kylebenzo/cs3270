using System.IO;
using Xunit;

namespace Cs3270.Tests
{
    public class P3270ConfigTests
    {
        [Fact]
        public void Defaults()
        {
            var conf = new P3270Config();
            Assert.True(conf.IsValid);
            Assert.Equal("localhost", conf.HostName);
            Assert.Equal("23", conf.HostPort);
            Assert.Equal(23, conf.HostPortNumber);
            Assert.Equal("3279-2", conf.ModelName);
            Assert.Equal("cp037", conf.CodePage);
            Assert.Equal("yes", conf.VerifyCert);
            Assert.Equal("no", conf.EnableTLS);
            Assert.Equal(28591, conf.Encoding.CodePage);
        }

        [Fact]
        public void ReadsFileOverridingArguments()
        {
            var conf = new P3270Config(cfgFile: P3270ClientTests.TestData("p3270_tls_ok.cfg"), hostName: "other", hostPort: "99");
            Assert.True(conf.IsValid);
            Assert.Equal("localhost", conf.HostName);
            Assert.Equal("58001", conf.HostPort);
            Assert.Equal("LU01QSWJ", conf.LuName);
            Assert.Equal("cics_py.trace", conf.TraceFile);
            Assert.Equal(".", conf.ScreensDir);
            Assert.Equal("no", conf.VerifyCert);
            Assert.Equal("yes", conf.EnableTLS);
        }

        [Fact]
        public void InvalidFile()
        {
            var conf = new P3270Config(cfgFile: P3270ClientTests.TestData("p3270_ko.cfg"));
            Assert.False(conf.IsValid);
            Assert.Equal(new[] { "codePage", "verifyCert" }, conf.InvalidAttributes);
        }

        [Theory]
        [InlineData("0")]
        [InlineData("65536")]
        [InlineData("abc")]
        [InlineData("")]
        public void InvalidPort(string port)
        {
            var conf = new P3270Config(hostPort: port);
            Assert.Equal(new[] { "hostPort" }, conf.InvalidAttributes);
        }

        [Fact]
        public void MissingScreensDirIsInvalid()
        {
            var conf = new P3270Config(screensDir: Path.Combine(Path.GetTempPath(), "cs3270-does-not-exist-" + System.Guid.NewGuid()));
            Assert.Equal(new[] { "screensDir" }, conf.InvalidAttributes);
        }

        [Fact]
        public void ParsingIgnoresCommentsTabsAndKeepsEqualsInValues()
        {
            var file = Path.GetTempFileName();
            try
            {
                File.WriteAllText(file, "# hostname = commented\n\thostname\t=  myhost  \r\n  LUName=LU1\nmodel = 3278-4\nverifyCert = NO\nunknown = x\ntraceFile = a=b.trc\n");
                var conf = new P3270Config(cfgFile: file);
                Assert.True(conf.IsValid);
                Assert.Equal("myhost", conf.HostName);
                Assert.Equal("LU1", conf.LuName);
                Assert.Equal("3278-4", conf.ModelName);
                Assert.Equal("no", conf.VerifyCert);
                Assert.Equal("a=b.trc", conf.TraceFile);
            }
            finally
            {
                File.Delete(file);
            }
        }

        [Fact]
        public void MissingFileThrows()
        {
            Assert.Throws<FileNotFoundException>(() => new P3270Config(cfgFile: "no-such-file.cfg"));
        }

        [Theory]
        [InlineData("cp037", 28591)]
        [InlineData("cp870", 28592)]
        [InlineData("cp875", 28597)]
        [InlineData("cp424", 28598)]
        [InlineData("cp1026", 28599)]
        [InlineData("cp1140", 28605)]
        [InlineData("cp880", 20866)]
        [InlineData("cp930", 28591)]
        public void EncodingForCodePage(string codePage, int windowsCodePage)
        {
            Assert.Equal(windowsCodePage, P3270Config.GetEncodingForCodePage(codePage).CodePage);
            Assert.Equal(windowsCodePage, new P3270Config(codePage: codePage).Encoding.CodePage);
        }

        [Fact]
        public void PrintConfig()
        {
            var output = new StringWriter { NewLine = "\n" };
            new P3270Config(traceFile: "t.trc").PrintConfig(output);
            Assert.Equal("Host Name      : localhost\nHost Port      : 23\nTerminal Model : 3279-2\nTrace File     : t.trc\n", output.ToString());
        }
    }
}
