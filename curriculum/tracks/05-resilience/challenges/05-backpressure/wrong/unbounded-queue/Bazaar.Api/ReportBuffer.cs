using System.Threading.Channels;

sealed class ReportBuffer
{
    private readonly Channel<ReportJob> jobs = Channel.CreateUnbounded<ReportJob>();
    public ChannelWriter<ReportJob> Writer => jobs.Writer;
    public ChannelReader<ReportJob> Reader => jobs.Reader;
    public int Started;
    public int Completed;
}

sealed record ReportJob(Guid Id);
