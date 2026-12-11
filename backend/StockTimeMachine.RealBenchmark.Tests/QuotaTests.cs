namespace StockTimeMachine.RealBenchmark.Tests;

public class QuotaTests
{
    [Fact]
    public void Retry_delay_reads_structured_retry_info()
    {
        const string body = "{\"error\":{\"details\":[{\"@type\":\"type.googleapis.com/google.rpc.RetryInfo\",\"retryDelay\":\"34977s\"}]}}";
        Assert.Equal(TimeSpan.FromSeconds(34977), GeminiEmbedder.RetryDelay(body));
    }

    [Fact]
    public void Retry_delay_reads_human_message()
    {
        const string body = "Please retry in 9h42m57.012010794s.";
        var delay = GeminiEmbedder.RetryDelay(body);
        Assert.NotNull(delay);
        Assert.Equal(9, (int)delay!.Value.TotalHours);
        Assert.Equal(42, delay.Value.Minutes);
    }

    [Fact]
    public void Retry_delay_is_null_when_absent()
    {
        Assert.Null(GeminiEmbedder.RetryDelay("{\"error\":{\"code\":500}}"));
    }
}
