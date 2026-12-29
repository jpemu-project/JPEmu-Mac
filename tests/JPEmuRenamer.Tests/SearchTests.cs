// JPEmu Renamer - SPDX-License-Identifier: GPL-3.0-or-later
using System.Text;
using JPEmuRenamer.Models;
using JPEmuRenamer.Services;

namespace JPEmuRenamer.Tests;

/// <summary>検索：かな・カナを区別しない、漢字は読みでも探せる</summary>
public class SearchTests
{
    private const string Frog = "カエルの為に鐘は鳴る", Peach = "桃太郎伝説", Unread = "未読の題名テスト";

    static SearchTests()
    {
        var before = JapaneseReading.Source;
        JapaneseReading.Source = s => s switch { Frog => "カエルのためにかねはなる", Peach => "ももたろうでんせつ", _ => null };
        JapaneseReading.Key(Frog);
        JapaneseReading.Key(Peach);
        JapaneseReading.Source = before;
    }

    private static bool Hit(string title, string q, string file = "")
    {
        var rom = file == "" ? null : new RomFile { Path = System.IO.Path.Combine("roms", file) };
        return new GameItem(rom == null ? MatchStatus.Missing : MatchStatus.Match, title, null, rom, "").Matches(q, JapaneseReading.Fold(q));
    }

    [Theory]
    [InlineData(Frog, "かえる")]
    [InlineData(Frog, "カエル")]
    [InlineData(Frog, "ｶｴﾙ")]
    [InlineData(Frog, "かね")]
    [InlineData(Frog, "カネ")]
    [InlineData(Frog, "鐘")]
    [InlineData(Peach, "でんせつ")]
    [InlineData(Peach, "伝説")]
    [InlineData("ＦＩＮＡＬ ＦＡＮＴＡＳＹ", "final")]
    [InlineData("Super Mario", "MARIO")]
    [InlineData("ヴァンパイア", "ゔぁん")]
    public void Finds(string title, string q) => Assert.True(Hit(title, q));

    [Theory]
    [InlineData(Frog, "いぬ")]
    [InlineData(Unread, "みどく")] // 読みをまだ求めていない題名は、ここで求めに行かない
    [InlineData(Frog, "゛")]
    [InlineData(Frog, "\u3000゛")]
    public void Does_not_find(string title, string q) => Assert.False(Hit(title, q));

    [Fact]
    public void Finds_file_names_with_split_voiced_marks()
    {
        var nfd = "ドラゴン.zip".Normalize(NormalizationForm.FormD);
        Assert.NotEqual("ドラゴン.zip", nfd);
        foreach (var q in new[] { "どらごん", "ドラゴン", "ﾄﾞﾗｺﾞﾝ", "どらごん".Normalize(NormalizationForm.FormD), "ZIP" })
            Assert.True(Hit("別の題名", q, nfd), q);
    }

    [Fact]
    public void Broken_text_does_not_throw()
    {
        Assert.False(Hit("a", "\ud800"));
        Assert.True(Hit("別", "abc", "\ud800ABC.zip"));
    }

    [Fact]
    public void Nothing_found_before_is_lost()
    {
        string[] titles = { Frog, Peach, "ｶﾞﾝﾊﾞﾚ", "Ⅲ㌔", "が゛", "İstanbul", "ß" };
        foreach (var t in titles)
            for (int i = 0; i < t.Length; i++)
                for (int n = 1; i + n <= t.Length; n++)
                    Assert.True(Hit(t, t.Substring(i, n)), t.Substring(i, n));
    }
}
