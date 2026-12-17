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
