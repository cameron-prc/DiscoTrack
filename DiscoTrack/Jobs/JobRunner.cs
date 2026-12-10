using DiscoTrack.Jobs.JobHandlers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DiscoTrack.Jobs;

public class JobRunner(
	IServiceProvider handlers,
	IJobQueue jobQueue,
	JobSettings settings,
	TimeProvider timeProvider,
	ILogger<JobRunner> logger) : IJobRunner
{
	public async Task Run(Job job, CancellationToken cancellationToken)
	{
		logger.LogInformation("{JobType} job {JobId} started", job.Type, job.Id);

		Job? retry = null;

		try
		{
			await ExecuteWithinTimeLimit(job, cancellationToken);
			job.MarkAsCompleted();
			logger.LogInformation("{JobType} job {JobId} completed", job.Type, job.Id);
		}
		catch (Exception exception)
		{
			var now = timeProvider.GetUtcNow().UtcDateTime;

			retry = exception switch
			{
				OperationCanceledException when cancellationToken.IsCancellationRequested => job.FailAsStopped(now),
				JobRetryException mayPass => job.Fail(mayPass.Errors, mayPass: true, now),
				JobFailedException failed => job.Fail(failed.Errors, mayPass: false, now),
				_ => job.Fail([exception.Message], mayPass: false, now),
			};

			if (retry is null)
			{
				logger.LogError(exception, "{JobType} job {JobId} failed on attempt {Attempt} and will not be tried again", job.Type, job.Id, job.Attempt);
			}
			else
			{
				logger.LogWarning("{JobType} job {JobId} failed on attempt {Attempt} and will be tried again at {NotBefore}: {Message}", job.Type, job.Id, job.Attempt, retry.NotBefore, exception.Message);
			}
		}

		await jobQueue.Save(job, retry, CancellationToken.None);
	}

	// A handler that hangs would hold up every job behind it, so it is stopped once the limit passes.
	// This relies on the handler giving up when its token is cancelled.
	private async Task ExecuteWithinTimeLimit(Job job, CancellationToken cancellationToken)
	{
		if (settings.TimeLimit <= TimeSpan.Zero)
		{
			await Execute(job, cancellationToken);

			return;
		}

		using var timeLimit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
		timeLimit.CancelAfter(settings.TimeLimit);

		try
		{
			await Execute(job, timeLimit.Token);
		}
		catch (OperationCanceledException) when (timeLimit.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
		{
			throw new JobRetryException($"The job ran longer than {settings.TimeLimit} and was stopped");
		}
	}

	private Task Execute(Job job, CancellationToken cancellationToken)
	{
		var handler = handlers.GetKeyedService<IJobHandler>(job.Type)
			?? throw new InvalidOperationException($"No handler for {job.Type} job {job.Id}");

		return handler.Execute(job, cancellationToken);
	}
}
