-- Each time a job ran: when, how it ended and what went wrong. Errors is a JSON array of text.
CREATE TABLE JobAttempts (
    JobId TEXT NOT NULL REFERENCES Jobs(Id) ON DELETE CASCADE,
    Number INTEGER NOT NULL,
    StartedAt TEXT NOT NULL,
    FinishedAt TEXT NOT NULL,
    Outcome TEXT NOT NULL,
    Errors TEXT NOT NULL,
    PRIMARY KEY (JobId, Number)
);
