-- When each scheduled job was last queued.
CREATE TABLE ScheduleRuns (
    JobType TEXT PRIMARY KEY,
    LastRunAt TEXT NOT NULL
);
