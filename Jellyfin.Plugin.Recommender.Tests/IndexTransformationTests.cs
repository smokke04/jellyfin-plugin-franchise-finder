using Jellyfin.Plugin.Recommender.Web;
using Xunit;

namespace Jellyfin.Plugin.Recommender.Tests;

public class IndexTransformationTests
{
    [Fact]
    public void InjectsOnceBeforeBody()
    {
        var once = IndexTransformation.Transform(new IndexTransformPayload { Contents = "<html><body><div></div></body></html>" });
        Assert.Contains("<script defer src=\"../Recommender/ClientScript?v=", once, System.StringComparison.Ordinal);
        Assert.EndsWith("</script></body></html>", once, System.StringComparison.Ordinal);
        Assert.Equal(once, IndexTransformation.Transform(new IndexTransformPayload { Contents = once }));
    }
}

public class IndexTransformationSafetyTests
{
    [Fact]
    public void LoginChunk_IsUntouched()
    {
        // Matched by the "index.html" pattern as a regex; must come back byte for byte.
        const string chunk = "\"use strict\";(self.webpackChunk=self.webpackChunk||[]).push([[17244],{1:function(){}}]);";
        Assert.Equal(chunk, IndexTransformation.Transform(new IndexTransformPayload { Contents = chunk }));
    }

    [Fact]
    public void NonHtml_IsUntouched()
    {
        const string js = "(self.webpackChunk=self.webpackChunk||[]).push([[1],{}]);";
        Assert.Equal(js, IndexTransformation.Transform(new IndexTransformPayload { Contents = js }));
    }
}
