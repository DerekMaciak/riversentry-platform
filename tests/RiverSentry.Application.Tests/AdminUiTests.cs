using RiverSentry.UI.Admin;

namespace RiverSentry.Application.Tests;

/// <summary>The data table controls: the library's styles stay inside their wrapper, and history reads as fields.</summary>
public sealed class AdminUiTests
{
    [Theory]
    [InlineData("body{margin:0}", ".rs-mud{margin:0}")]
    [InlineData("html,body{a:b}", ".rs-mud{a:b}")]
    [InlineData(":root{--x:1}", ".rs-mud{--x:1}")]
    [InlineData("*,::before{box-sizing:border-box}", ".rs-mud *,.rs-mud ::before{box-sizing:border-box}")]
    [InlineData("html *:focus{o:n}", ".rs-mud *:focus{o:n}")]
    [InlineData(".a:not(.b,.c) > p{a:b}", ".rs-mud .a:not(.b,.c) > p{a:b}")]
    [InlineData("a[data-x=\",{\"]{c:\"}\"}", ".rs-mud a[data-x=\",{\"]{c:\"}\"}")]
    [InlineData("/* body{} */@charset \"utf-8\";p{a:b}", "@charset \"utf-8\";.rs-mud p{a:b}")]
    [InlineData("@media (max-width:5px){h1{a:b}}", "@media (max-width:5px){.rs-mud h1{a:b}}")]
    [InlineData("@keyframes k{from{a:b}to{a:c}}", "@keyframes k{from{a:b}to{a:c}}")]
    [InlineData(".scroll-locked{overflow:hidden}", ".scroll-locked{overflow:hidden}")]
    public void Every_rule_is_limited_to_the_wrapper(string css, string expected) =>
        Assert.Equal(expected, ScopedStyles.Limit(css, ".rs-mud"));

    [Fact]
    public void The_library_style_sheet_has_no_rule_left_for_the_whole_page()
    {
        var css = ScopedStyles.MudCss;
        Assert.True(css.Length > 100_000);
        var loose = new List<string>();
        var depth = 0;
        var keyframes = -1;
        var start = 0;
        for (var i = 0; i < css.Length; i++)
        {
            if (css[i] is '"' or '\'')
            {
                var quote = css[i];
                for (i++; i < css.Length && css[i] != quote; i++)
                    if (css[i] == '\\') i++;
            }
            else if (css[i] == '{')
            {
                var head = css[start..i].Trim();
                if (head.Contains("keyframes")) keyframes = depth;
                else if (keyframes < 0 && !head.StartsWith('@') && !head.Contains(".rs-mud") && !head.StartsWith(".scroll-locked"))
                    loose.Add(head);
                depth++;
                start = i + 1;
            }
            else if (css[i] == '}')
            {
                if (--depth == keyframes) keyframes = -1;
                start = i + 1;
            }
            else if (css[i] == ';') start = i + 1;
        }
        Assert.Equal(0, depth);
        Assert.Empty(loose);
    }

    [Fact]
    public void Before_and_after_are_listed_by_field()
    {
        var changes = RsChanges.From(
            """{"Name":"Old","IsActive":true,"Notes":null}""", """{"Name":"New","IsActive":false}""",
            (field, value) => field == "Name" && value == "New" ? "Newer" : value);

        Assert.Equal(
            [new("Name", "Old", "Newer"), new("IsActive", "yes", "no"), new RsChange("Notes", "(empty)", null)], changes);
        Assert.Empty(RsChanges.From(null, ""));
        Assert.Equal("not json", Assert.Single(RsChanges.From(null, "not json")).After);
    }
}
