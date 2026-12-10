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

		var number = job.Attempts;
		var startedAt = job.StartedAt ?? job.UpdatedAt;
		var outcome = JobAttemptOutcome.Completed;
		IReadOnlyList<string> errors = [];

		try
		{
			await ExecuteWithinTimeLimit(job, cancellationToken);
			job.MarkAsCompleted();
			logger.LogInformation("{JobType} job {JobId} completed", job.Type, job.Id);
		}
		catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
		{
			job.MarkAsInterrupted();
			outcome = JobAttemptOutcome.Interrupted;
			logger.LogWarning("{JobType} job {JobId} stopped part way and will start again", job.Type, job.Id);
		}
		catch (Exception exception)
		{
			errors = exception is JobFailedException failed ? failed.Errors : [exception.Message];
			outcome = job.Fail(errors, mayPass: exception is JobRetryException, timeProvider.GetUtcNow().UtcDateTime);

			if (outcome == JobAttemptOutcome.WillRetry)
			{
				logger.LogWarning("{JobType} job {JobId} failed on attempt {Attempts} and will run again at {NotBefore}: {Message}", job.Type, job.Id, job.Attempts, job.NotBefore, exception.Message);
			}
			else
			{
				logger.LogError(exception, "{JobType} job {JobId} failed after {Attempts} attempts", job.Type, job.Id, job.Attempts);
			}
		}

		await jobQueue.Save(job, new JobAttempt(job.Id, number, startedAt, job.UpdatedAt, outcome, errors), CancellationToken.None);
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
