using Meta.Chat;
using Xunit;

namespace Tests.Meta.Chat;

public class ChatLinksTests
{
    [Theory]
    [InlineData("Ура, поц.панк тоск С тлфн")]
    [InlineData("слово.слово")]
    [InlineData("пример.xn--unknown")]
    [InlineData("example.com2")]
    [InlineData("example.com_текст")]
    public void AllowsTextWithoutLinks(string value)
    {
        Assert.False(ChatLinks.ContainsLink(value));
    }

    [Theory]
    [InlineData("поц.панк,example.com")]
    [InlineData("Слушай на radio.example.FM.")]
    [InlineData("example.app/path")]
    [InlineData("пример.РФ")]
    [InlineData("пример。рф")]
    [InlineData("xn--e1afmkfd.xn--p1ai")]
    [InlineData("https://поц.панк")]
    [InlineData("//host/path")]
    [InlineData("mailto:abc@host")]
    [InlineData("localhost:8080")]
    [InlineData("192.0.2.1:8080")]
    [InlineData("[2001:db8::1]")]
    [InlineData("[ссылка](page)")]
    [InlineData("<a href='page'>ссылка</a>")]
    public void DetectsLinks(string value)
    {
        Assert.True(ChatLinks.ContainsLink(value));
    }
}
