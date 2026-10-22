namespace NbaBetMotor.Application.DepthCharts;

public interface IDepthChartJobRunner
{
    Task<DepthChartAcceptedResponse> StartAsync(StartDepthChartRequest request, CancellationToken cancellationToken = default);
    Task<DepthChartAcceptedResponse> RetryAsync(long runId, RetryDepthChartRequest request, CancellationToken cancellationToken = default);
    bool CanCancel(long runId);
    bool Cancel(long runId);
    string GetExecutionState(long runId);
}
