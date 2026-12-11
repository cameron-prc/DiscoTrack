using Microsoft.Extensions.Logging;

namespace DiscoTrack.Jobs;

public class JobRunner(
	IServiceProvider services,
	IEnumerable<JobRegistration> registrations,
	IJobStore jobStore,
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
			// A job the app stopped part way counts as an attempt, so work that stops the app is not tried for ever
			(IReadOnlyList<string> Errors, bool MayPass) failure = exception switch
			{
				OperationCanceledException when cancellationToken.IsCancellationRequested => ([Job.StoppedError], true),
				JobRetryException mayPass => (mayPass.Errors, true),
				JobFailedException failed => (failed.Errors, false),
				_ => ([exception.Message], false),
			};

			job.Fail(failure.Errors);
			retry = failure.MayPass && JobRetryPolicy.CanRetry(job) ? JobRetryPolicy.Retry(job, timeProvider.GetUtcNow().UtcDateTime) : null;

			if (retry is null)
			{
				logger.LogError(exception, "{JobType} job {JobId} failed on attempt {Attempt} and will not be tried again", job.Type, job.Id, job.Attempt);
			}
			else
			{
				logger.LogWarning("{JobType} job {JobId} failed on attempt {Attempt} and will be tried again at {NotBefore}: {Message}", job.Type, job.Id, job.Attempt, retry.NotBefore, exception.Message);
			}
		}

		await jobStore.Save(job, retry, CancellationToken.None);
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
		var registration = registrations.FirstOrDefault(registration => registration.Type == job.Type)
			?? throw new InvalidOperationException($"No handler for {job.Type} job {job.Id}");

		return registration.Run(services, job, cancellationToken);
	}
}
