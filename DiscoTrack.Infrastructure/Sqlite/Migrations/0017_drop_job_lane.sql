-- Which provider's pause holds a job back is now worked out from the job's type, not stored with the job.
ALTER TABLE Jobs DROP COLUMN Lane;
