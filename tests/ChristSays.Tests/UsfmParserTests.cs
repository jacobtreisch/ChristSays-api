using ChristSays.Core.Bible;

namespace ChristSays.Tests;

public class UsfmParserTests
{
    // Shaped like the eBible.org engwebp files: word-level Strong's markup, footnotes, and \wj for the words of Jesus.
    private const string Matthew = """
        \id MAT 40-MAT-web.sfm World English Bible (WEB)
        \h Matthew
        \toc1 The Good News According to Matthew
        \mt1 The Good News According to Matthew
        \c 11
        \s1 Rest for the weary
        \p
        \v 27 \wj “All things have been delivered to me by my Father.\wj*
        \v 28 \wj “Come to me, all you who labor and are heavily burdened, and I will give you rest.\f + \fr 11:28 \ft A footnote that must not appear.\f*\wj*
        \v 29 \wj Take my yoke upon you and learn from me, for I am \+w gentle|strong="G4239"\+w* and lowly in heart;\wj*
        \q1 \wj and you will find rest for your souls.\wj*
        \v 30 \wj For my yoke is easy, and my burden is light.”\wj*
        \c 12
        \p
        \v 1 At that time, Jesus went on the Sabbath day through the grain fields.
        \v 2 But the Pharisees, when they saw it, said to him, “Behold, \wj ...\wj* your disciples do what is not lawful.”
        \v 3 But he said to them, \wj “Haven’t you read what David did?\wj*
        """;

    [Fact]
    public void Reads_the_book_code()
    {
        Assert.Equal("MAT", UsfmParser.BookCode(Matthew));
    }

    [Fact]
    public void Splits_verses_by_chapter()
    {
        var verses = UsfmParser.Parse(Matthew);
        Assert.Equal(7, verses.Count);
        Assert.Equal((11, 27), (verses[0].Chapter, verses[0].Verse));
        Assert.Equal((12, 3), (verses[^1].Chapter, verses[^1].Verse));
    }

    [Fact]
    public void Drops_footnotes_headings_and_word_markup()
    {
        var v28 = UsfmParser.Parse(Matthew).Single(v => v.Chapter == 11 && v.Verse == 28);
        Assert.DoesNotContain("footnote", v28.Text);
        Assert.DoesNotContain("\\", v28.Text);
        Assert.Equal("“Come to me, all you who labor and are heavily burdened, and I will give you rest.", v28.Text);

        var v29 = UsfmParser.Parse(Matthew).Single(v => v.Chapter == 11 && v.Verse == 29);
        Assert.Equal("Take my yoke upon you and learn from me, for I am gentle and lowly in heart; and you will find rest for your souls.", v29.Text);
        Assert.DoesNotContain("strong", v29.Text);
    }

    [Fact]
    public void Marks_the_words_of_Jesus()
    {
        var verses = UsfmParser.Parse(Matthew);
        var v30 = verses.Single(v => v.Chapter == 11 && v.Verse == 30);
        Assert.Equal(v30.Text, v30.JesusText);
        Assert.All(v30.Segments, s => Assert.True(s.J));

        var narrative = verses.Single(v => v.Chapter == 12 && v.Verse == 1);
        Assert.Null(narrative.JesusText);
        Assert.All(narrative.Segments, s => Assert.False(s.J));
    }

    [Fact]
    public void Mixed_verses_keep_both_colours_and_ignore_red_punctuation()
    {
        var verses = UsfmParser.Parse(Matthew);
        var v3 = verses.Single(v => v.Chapter == 12 && v.Verse == 3);
        Assert.Equal("But he said to them, “Haven’t you read what David did?", v3.Text);
        Assert.Equal("“Haven’t you read what David did?", v3.JesusText);
        Assert.Equal(2, v3.Segments.Count);
        Assert.False(v3.Segments[0].J);
        Assert.True(v3.Segments[1].J);
        Assert.Equal(v3.Text, string.Concat(v3.Segments.Select(s => s.T)));

        // Red-letter markup around punctuation alone doesn't count as words of Jesus.
        var v2 = verses.Single(v => v.Chapter == 12 && v.Verse == 2);
        Assert.Null(v2.JesusText);
    }
}
