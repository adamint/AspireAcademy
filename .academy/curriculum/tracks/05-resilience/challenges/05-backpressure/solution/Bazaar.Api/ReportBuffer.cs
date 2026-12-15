using System.Threading.Channels;

sealed class ReportBuffer
{
    private readonly Channel<ReportJob> jobs = Channel.CreateBounded<ReportJob>(
        new BoundedChannelOptions(2) { SingleReader = true, FullMode = BoundedChannelFullMode.Wait });
    public ChannelWriter<ReportJob> Writer => jobs.Writer;
    public ChannelReader<ReportJob> Reader => jobs.Reader;
    public int Started;
    public int Completed;
}

sealed record ReportJob(Guid Id);
