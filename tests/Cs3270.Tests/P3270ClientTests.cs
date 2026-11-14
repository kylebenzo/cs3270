using System;
using System.IO;
using System.Text;
using Xunit;

namespace Cs3270.Tests
{
    /// <summary>Port of p3270/test/test_p3270.py, plus tests for behaviour specific to the C# port.</summary>
    public class P3270ClientTests
    {
        private const string ValidResponse = "U F U C(localhost) I 2 24 80 8 2 0x0 0.000\nok\n";
        private const string InvalidConnectResponse =
            "data: Connect to localhost, port 58001: Connection refused\nL U U N N 2 24 80 0 0 0x0 -\nerror\n";
        private const string InvalidResponse = "\n";
        private const string DisconnectedResponse =
            "data: Unknown action: NoOpCommand\nL U U N N 2 24 80 0 0 0x0 -\nerror\n";

        private readonly FakeS3270Process _fake1 = new FakeS3270Process();
        private readonly FakeS3270Process _fake3 = new FakeS3270Process();
        private readonly P3270Client _client1;
        private readonly P3270Client _client3;

        public P3270ClientTests()
        {
            _client1 = new P3270Client(configFile: TestData("p3270_ok.cfg"), processFactory: _fake1.Start);
            _client3 = new P3270Client(configFile: TestData("p3270_tls_ok.cfg"), processFactory: _fake3.Start);
        }

        internal static string TestData(string name) => Path.Combine(AppContext.BaseDirectory, "TestData", name);

        private void ReplyOk() => _fake1.Reply(ValidResponse);

        private void AssertSent(string cmd) => Assert.Equal(cmd + "\n", Encoding.Latin1.GetString(_fake1.Written));

        [Fact]
        public void Creation()
        {
            Assert.True(_client1.Conf.IsValid);
            var ex = Assert.Throws<InvalidConfigurationException>(
                () => new P3270Client(configFile: TestData("p3270_ko.cfg"), processFactory: new FakeS3270Process().Start));
            Assert.Equal(new[] { "codePage", "verifyCert" }, ex.InvalidAttributes);
        }

        [Fact]
        public void ConnectOk()
        {
            ReplyOk();
            Assert.True(_client1.Connect());
            AssertSent("Connect(B:LU01QSWJ@localhost)");
        }

        [Fact]
        public void TlsConnectOk()
        {
            _fake3.Reply(ValidResponse);
            Assert.True(_client3.Connect());
            Assert.Equal("Connect(L:LU01QSWJ@localhost)\n", Encoding.Latin1.GetString(_fake3.Written));
        }

        [Fact]
        public void ConnectWithoutLuName()
        {
            var fake = new FakeS3270Process();
            using var client = new P3270Client(hostName: "myhost", processFactory: fake.Start);
            fake.Reply(ValidResponse);
            Assert.True(client.Connect());
            Assert.Equal("Connect(B:myhost)\n", Encoding.Latin1.GetString(fake.Written));
        }

        [Fact]
        public void ConnectKo()
        {
            _fake1.Reply(InvalidConnectResponse);
            Assert.False(_client1.Connect());
            Assert.Equal("Connect to localhost, port 58001: Connection refused", _client1.Emulator.Buffer);
        }

        [Fact]
        public void EndSessionDoesNotWaitForAReply()
        {
            // Nothing is queued on stdout: Quit must not try to read.
            Assert.True(_client1.EndSession());
            AssertSent("Quit");
        }

        [Theory]
        [InlineData("Disconnect", nameof(P3270Client.Disconnect))]
        [InlineData("Enter", nameof(P3270Client.SendEnter))]
        [InlineData("BackSpace", nameof(P3270Client.SendBackSpace))]
        [InlineData("BackTab", nameof(P3270Client.SendBackTab))]
        [InlineData("Home", nameof(P3270Client.SendHome))]
        [InlineData("Tab", nameof(P3270Client.SendTab))]
        [InlineData("Clear", nameof(P3270Client.ClearScreen))]
        [InlineData("Delete", nameof(P3270Client.DelChar))]
        [InlineData("DeleteField", nameof(P3270Client.DelField))]
        [InlineData("DeleteWord", nameof(P3270Client.DelWord))]
        [InlineData("Erase", nameof(P3270Client.EraseChar))]
        [InlineData("Down", nameof(P3270Client.MoveCursorDown))]
        [InlineData("Up", nameof(P3270Client.MoveCursorUp))]
        [InlineData("Left", nameof(P3270Client.MoveCursorLeft))]
        [InlineData("Right", nameof(P3270Client.MoveCursorRight))]
        [InlineData("Home", nameof(P3270Client.MoveToFirstInputField))]
        [InlineData("Wait(20, 3270mode)", nameof(P3270Client.WaitFor3270Mode))]
        [InlineData("Wait(20, disconnect)", nameof(P3270Client.WaitForDisconnect))]
        [InlineData("Wait(20, inputField)", nameof(P3270Client.WaitForField))]
        [InlineData("Wait(20, nvtmode)", nameof(P3270Client.WaitForNVTMode))]
        [InlineData("Wait(20, output)", nameof(P3270Client.WaitForOutput))]
        [InlineData("Wait(20, seconds)", nameof(P3270Client.WaitForTimeout))]
        [InlineData("Wait(20, unlock)", nameof(P3270Client.WaitForUnlock))]
        public void SimpleCommands(string cmd, string method)
        {
            ReplyOk();
            var result = (bool)typeof(P3270Client).GetMethod(method)!.Invoke(_client1, null)!;
            Assert.True(result);
            AssertSent(cmd);
        }

        [Fact]
        public void SendPF()
        {
            ReplyOk();
            Assert.True(_client1.SendPF(7));
            AssertSent("PF(7)");
            _fake1.ClearWritten();
            Assert.False(_client1.SendPF(37));
            Assert.False(_client1.SendPF(0));
            Assert.False(_client1.SendPF(-3));
            Assert.Empty(_fake1.Written);
        }

        [Fact]
        public void SendPA()
        {
            ReplyOk();
            Assert.True(_client1.SendPA(3));
            AssertSent("PA(3)");
            _fake1.ClearWritten();
            Assert.False(_client1.SendPA(5));
            Assert.False(_client1.SendPA(0));
            Assert.False(_client1.SendPA(-3));
            Assert.Empty(_fake1.Written);
        }

        [Fact]
        public void SendKeysSendsEveryKey()
        {
            for (var i = 0; i < 5; i++) ReplyOk();
            Assert.True(_client1.SendKeys("ab\t\b\n"));
            AssertSent("Key(a)\nKey(b)\nTab\nBackSpace\nEnter");
        }

        [Fact]
        public void SendKeysStopsAtFirstFailure()
        {
            ReplyOk();
            _fake1.Reply("L U U N N 2 24 80 0 0 0x0 -\nerror\n");
            Assert.False(_client1.SendKeys("abc"));
            AssertSent("Key(a)\nKey(b)");
        }

        [Fact]
        public void MoveTo()
        {
            ReplyOk();
            Assert.True(_client1.MoveTo(5, 20));
            AssertSent("MoveCursor(4, 19)");
        }

        [Fact]
        public void MoveToNegative()
        {
            // A negative value is treated as 0 by s3270.
            ReplyOk();
            Assert.True(_client1.MoveTo(-10, -10));
            AssertSent("MoveCursor(-11, -11)");
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void SendText(bool asterisks)
        {
            ReplyOk();
            Assert.True(_client1.SendText("CEMT I TASK", asterisks));
            AssertSent("String(\"CEMT I TASK\")");
        }

        [Fact]
        public void SaveScreenHtml()
        {
            ReplyOk();
            Assert.True(_client1.SaveScreen("myscreen.html"));
            AssertSent($"PrintText(html, {Path.Combine(_client1.Conf.ScreensDir!, "myscreen.html")})");
        }

        [Fact]
        public void SaveScreenRtf()
        {
            ReplyOk();
            Assert.True(_client1.SaveScreen("myscreen.rtf", "rtf"));
            AssertSent($"PrintText(rtf, {Path.Combine(_client1.Conf.ScreensDir!, "myscreen.rtf")})");
        }

        [Fact]
        public void SaveScreenTxt()
        {
            ReplyOk();
            Assert.True(_client1.SaveScreen("myscreen.txt", "txt"));
            AssertSent($"PrintText(file, {Path.Combine(_client1.Conf.ScreensDir!, "myscreen.txt")})");
        }

        [Fact]
        public void SaveScreenPdfIsRejected()
        {
            Assert.False(_client1.SaveScreen("myscreen.pdf", "pdf"));
            Assert.Empty(_fake1.Written);
        }

        [Fact]
        public void IsConnected()
        {
            ReplyOk();
            Assert.True(_client1.IsConnected());
            AssertSent("NoOpCommand");
        }

        [Fact]
        public void IsConnectedWhileNotConnected()
        {
            _fake1.Reply(DisconnectedResponse);
            Assert.False(_client1.IsConnected());
            AssertSent("NoOpCommand");
            Assert.Equal("Unknown action: NoOpCommand", _client1.Emulator.Buffer);
        }

        [Fact]
        public void StatusMessage()
        {
            ReplyOk();
            _client1.SendEnter();
            var status = _client1.Emulator.StatusMsg!;
            Assert.True(status.IsValid);
            Assert.Equal("Unlocked", status.KeyboardState);
            Assert.Equal("Formatted", status.ScreenFormatting);
            Assert.Equal("Unprotected", status.FieldProtection);
            Assert.True(status.ConnectionState);
            Assert.Equal("3270", status.EmulatorMode);
            Assert.Equal("2", status.ModelNumber);
            Assert.Equal((24, 80), status.ScreenDefinition);
            Assert.Equal((9, 3), status.CursorPosition);
            Assert.Equal("0x0", status.WindowId);
            Assert.Equal("0.000", status.ExecTime);
        }

        [Fact]
        public void InvalidStatusMessage()
        {
            _fake1.Reply(InvalidResponse);
            _client1.IsConnected();
            var status = _client1.Emulator.StatusMsg!;
            Assert.False(status.IsValid);
            Assert.Null(status.KeyboardState);
            Assert.Null(status.ScreenFormatting);
            Assert.Null(status.FieldProtection);
            Assert.Null(status.ConnectionState);
            Assert.Null(status.EmulatorMode);
            Assert.Null(status.ModelNumber);
            Assert.Null(status.ScreenDefinition);
            Assert.Null(status.CursorPosition);
            Assert.Null(status.WindowId);
            Assert.Null(status.ExecTime);
        }

        [Fact]
        public void PrintScreen()
        {
            var screenData = File.ReadAllBytes(TestData("screen.data"));
            var expected = new string('*', 80) + "\n" + File.ReadAllText(TestData("screen.txt")) + new string('*', 80) + "\n";
            _fake1.Reply(screenData);
            _fake1.Reply(ValidResponse);

            var output = new StringWriter { NewLine = "\n" };
            _client1.PrintScreen(output);

            AssertSent("PrintText(string)");
            Assert.Equal(expected, output.ToString());
        }

        [Fact]
        public void ReadTextAtPosition()
        {
            _fake1.Reply("data: Hello\n" + ValidResponse);
            Assert.Equal("Hello", _client1.ReadTextAtPosition(2, 3, 5));
            AssertSent("Ascii(1,2,5)");
        }

        [Fact]
        public void FoundTextAtPosition()
        {
            _fake1.Reply("data: Hello\n" + ValidResponse);
            Assert.True(_client1.FoundTextAtPosition(1, 1, "Hello"));
            _fake1.Reply("data: Hallo\n" + ValidResponse);
            Assert.False(_client1.FoundTextAtPosition(1, 1, "Hello"));
        }

        [Fact]
        public void ReadTextArea()
        {
            _fake1.Reply("data: abc\ndata: def\n" + ValidResponse);
            Assert.Equal(new[] { "abc", "def" }, _client1.ReadTextArea(1, 2, 2, 3));
            AssertSent("Ascii(0,1,2,3)");

            _fake1.Reply("data: abc\n" + ValidResponse);
            Assert.Equal(new[] { "abc" }, _client1.ReadTextArea(1, 2, 1, 3));
        }

        [Fact]
        public void ReadTextAreaRejectsInvalidArguments()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => _client1.ReadTextArea(0, 1, 1, 1));
            Assert.Throws<ArgumentOutOfRangeException>(() => _client1.ReadTextArea(1, 1, 1, 0));
            Assert.Empty(_fake1.Written);
        }

        [Fact]
        public void TrySendTextToField()
        {
            for (var i = 0; i < 3; i++) ReplyOk();
            _fake1.Reply("data: USER01\n" + ValidResponse);
            Assert.True(_client1.TrySendTextToField("USER01", 3, 10));
            AssertSent("MoveCursor(2, 9)\nDeleteField\nString(\"USER01\")\nAscii(2,9,6)");
        }

        [Fact]
        public void WaitCommandsWithArguments()
        {
            for (var i = 0; i < 6; i++) ReplyOk();
            _client1.Timeout = 5;
            Assert.True(_client1.WaitForCursorAt(2, 3));
            Assert.True(_client1.WaitForCursorAtOffset(100));
            Assert.True(_client1.WaitForFieldAt(4, 5));
            Assert.True(_client1.WaitForFieldAtOffset(200));
            Assert.True(_client1.WaitForStringAt(6, 7, "READY"));
            Assert.True(_client1.WaitForStringAtOffset(300, "READY"));
            AssertSent("Wait(5, cursorAt, 2, 3)\nWait(5, cursorAt, 100)\nWait(5, inputFieldAt, 4, 5)\n"
                       + "Wait(5, inputFieldAt, 200)\nWait(5, stringAt, 6, 7, READY)\nWait(5, stringAt, 300, READY)");
        }

        [Fact]
        public void BufferIsClearedBetweenCommands()
        {
            _fake1.Reply("data: Hello\n" + ValidResponse);
            _client1.ReadTextAtPosition(1, 1, 5);
            ReplyOk();
            _client1.SendEnter();
            Assert.Null(_client1.Emulator.Buffer);
        }

        [Fact]
        public void EndOfStreamIsAFailureNotAHang()
        {
            Assert.False(_client1.SendEnter());
            Assert.False(_client1.Emulator.StatusMsg!.IsValid);
        }

        [Fact]
        public void ReplyWithoutFinalNewlineIsAccepted()
        {
            _fake1.Reply("U F U C(localhost) I 2 24 80 8 2 0x0 0.000\nok");
            Assert.True(_client1.SendEnter());
        }

        [Fact]
        public void CrLfLineEndingsAreAccepted()
        {
            _fake1.Reply("data: Hello\r\nU F U C(localhost) I 2 24 80 8 2 0x0 0.000\r\nok\r\n");
            Assert.Equal("Hello", _client1.ReadTextAtPosition(1, 1, 5));
            Assert.True(_client1.Emulator.StatusMsg!.IsValid);
        }

        [Fact]
        public void Args()
        {
            Assert.Equal(
                new[] { P3270Client.ExecutableName, "-model", "3279-2", "-port", "58001", "-charset", "cp037", "-trace", "-tracefile", "cics_py.trace" },
                _fake1.StartArgs);
            Assert.Equal(
                new[] { P3270Client.ExecutableName, "-model", "3279-2", "-port", "58001", "-charset", "cp037", "-trace", "-tracefile", "cics_py.trace", "-noverifycert" },
                _fake3.StartArgs);
        }

        [Fact]
        public void ArgsFromConstructorParameters()
        {
            var fake = new FakeS3270Process();
            using var client = new P3270Client(hostName: "h", hostPort: 992, modelName: "3278-5", verifyCert: false,
                codePage: "cp277", path: Path.Combine("opt", "x3270"), processFactory: fake.Start);
            Assert.Equal(
                new[] { Path.Combine("opt", "x3270", P3270Client.ExecutableName), "-model", "3278-5", "-port", "992", "-charset", "cp277", "-noverifycert" },
                fake.StartArgs);
        }

        [Fact]
        public void InvalidConstructorParametersThrow()
        {
            Assert.Throws<InvalidConfigurationException>(() => new P3270Client(modelName: "3270-9", processFactory: new FakeS3270Process().Start));
            Assert.Throws<InvalidConfigurationException>(() => new P3270Client(hostPort: 70000, processFactory: new FakeS3270Process().Start));
            Assert.Throws<InvalidConfigurationException>(() => new P3270Client(codePage: "cp999", processFactory: new FakeS3270Process().Start));
        }

        [Fact]
        public void DisposeSendsQuitAndDisposesProcess()
        {
            var fake = new FakeS3270Process();
            var client = new P3270Client(processFactory: fake.Start);
            client.Dispose();
            Assert.Equal("Quit\n", Encoding.Latin1.GetString(fake.Written));
            Assert.True(fake.Disposed);
        }

        [Fact]
        public void DisposeAfterEndSessionDoesNotSendQuitTwice()
        {
            var fake = new FakeS3270Process();
            var client = new P3270Client(processFactory: fake.Start);
            client.EndSession();
            client.Dispose();
            Assert.Equal("Quit\n", Encoding.Latin1.GetString(fake.Written));
        }

        [Fact]
        public void NonLatin1CodePageUsesMatchingEncoding()
        {
            var fake = new FakeS3270Process();
            using var client = new P3270Client(codePage: "cp880", processFactory: fake.Start);
            var koi8 = P3270Config.GetEncodingForCodePage("cp880");
            fake.Reply(koi8.GetBytes("data: Привет\n" + ValidResponse));
            Assert.Equal("Привет", client.ReadTextAtPosition(1, 1, 6));

            fake.ClearWritten();
            fake.Reply(ValidResponse);
            client.SendText("Мир");
            Assert.Equal("String(\"Мир\")\n", koi8.GetString(fake.Written));
        }
    }
}
