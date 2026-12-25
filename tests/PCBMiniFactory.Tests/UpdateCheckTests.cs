using PCBMiniFactory.Machine;
using System;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;
using Xunit;

namespace PCBMiniFactory.Tests
{
    public class UpdateCheckTests
    {
        private static readonly DateTime Now = new DateTime(2027, 1, 10, 12, 0, 0, DateTimeKind.Utc);

        private int _requests;

        private UpdateCheck Answering(string root, string answer) => new UpdateCheck(root, _ =>
        {
            _requests++;
            return answer == null ? throw new HttpRequestException("no network") : Task.FromResult(answer);
        });

        private static string Tag(string tag) => "{\"tag_name\":\"" + tag + "\"}";

        [Theory]
        [InlineData("0.1.0", "v0.2.0", "0.2.0")]
        [InlineData("0.9.0", "v0.10.0", "0.10.0")]
        [InlineData("0.2.0", "v0.2.0", null)]
        [InlineData("0.3.0", "v0.2.0", null)]
        [InlineData("0.2.0-beta.1", "v0.2.0", "0.2.0")]
        [InlineData("0.3.0-beta.1", "v0.2.0", null)]
        [InlineData("0.1.0", "v0.2.0-beta.1", null)]
        [InlineData("0.1.0", "v0.2.0/../../evil", null)]
        public async Task ReportsOnlyNewerReleases(string own, string tag, string expected)
        {
            using var temp = new TestData.TempDirectory();

            Assert.Equal(expected, await Answering(temp.Path, Tag(tag)).FindNewerAsync(own, Now));
        }

        [Theory]
        [InlineData("0.0.0-dev")]
        [InlineData("")]
        [InlineData(null)]
        public async Task LocalBuild_DoesNotAsk(string own)
        {
            using var temp = new TestData.TempDirectory();

            Assert.Null(await Answering(temp.Path, Tag("v9.0.0")).FindNewerAsync(own, Now));
            Assert.Equal(0, _requests);
        }

        [Fact]
        public async Task AsksOncePerDay_AndRemembersTheAnswer()
        {
            using var temp = new TestData.TempDirectory();

            Assert.Equal("0.2.0", await Answering(temp.Path, Tag("v0.2.0")).FindNewerAsync("0.1.0", Now));
            Assert.Equal("0.2.0", await Answering(temp.Path, Tag("v0.3.0")).FindNewerAsync("0.1.0", Now.AddHours(23)));
            Assert.Equal(1, _requests);
            Assert.Null(await Answering(temp.Path, Tag("v0.3.0")).FindNewerAsync("0.2.0", Now.AddHours(23)));
            Assert.Equal("0.3.0", await Answering(temp.Path, Tag("v0.3.0")).FindNewerAsync("0.1.0", Now.AddHours(25)));
            Assert.Equal(2, _requests);
        }

        [Fact]
        public async Task ClockSetBack_AsksAgain()
        {
            using var temp = new TestData.TempDirectory();
            await Answering(temp.Path, Tag("v0.2.0")).FindNewerAsync("0.1.0", Now.AddYears(1));

            Assert.Equal("0.3.0", await Answering(temp.Path, Tag("v0.3.0")).FindNewerAsync("0.1.0", Now));
        }

        [Fact]
        public async Task SwitchedOff_DoesNotAsk_AndStaysOff()
        {
            using var temp = new TestData.TempDirectory();
            var check = Answering(temp.Path, Tag("v0.2.0"));
            Assert.True(check.Enabled);
            await check.FindNewerAsync("0.1.0", Now);

            check.Enabled = false;

            Assert.Null(await check.FindNewerAsync("0.1.0", Now.AddDays(3)));
            Assert.Equal(1, _requests);
            Assert.False(new UpdateCheck(temp.Path).Enabled);
        }

        [Fact]
        public async Task SwitchedOffWhileAsking_StaysOff()
        {
            using var temp = new TestData.TempDirectory();
            var check = new UpdateCheck(temp.Path, _ =>
            {
                new UpdateCheck(temp.Path).Enabled = false;
                return Task.FromResult(Tag("v0.2.0"));
            });

            Assert.Null(await check.FindNewerAsync("0.1.0", Now));
            Assert.False(check.Enabled);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("<html>")]
        [InlineData("{}")]
        [InlineData("[]")]
        [InlineData("{\"tag_name\":5}")]
        public async Task NoUsableAnswer_IsSilent_AndTriesAgainNextTime(string answer)
        {
            using var temp = new TestData.TempDirectory();

            Assert.Null(await Answering(temp.Path, answer).FindNewerAsync("0.1.0", Now));
            Assert.Equal("0.2.0", await Answering(temp.Path, Tag("v0.2.0")).FindNewerAsync("0.1.0", Now.AddMinutes(1)));
        }

        [Fact]
        public async Task DamagedFile_CountsAsNew()
        {
            using var temp = new TestData.TempDirectory();
            File.WriteAllText(Path.Combine(temp.Path, "updates.json"), "{ broken");

            Assert.Equal("0.2.0", await Answering(temp.Path, Tag("v0.2.0")).FindNewerAsync("0.1.0", Now));
        }

        [Fact]
        public void Page_IsAlwaysTheOwnRepository()
        {
            Assert.Equal("https://github.com/VGottselig/PCBMiniFactory/releases/tag/v0.2.0", UpdateCheck.PageOf("0.2.0"));
            Assert.Throws<ArgumentException>(() => UpdateCheck.PageOf("https://example.com"));
        }
    }
}
