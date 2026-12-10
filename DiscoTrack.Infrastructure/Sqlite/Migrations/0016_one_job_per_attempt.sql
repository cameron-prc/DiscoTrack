-- Each try at a piece of work is now its own job, so the separate record of attempts goes.
-- Jobs already stored are dropped with it: they were history and work that will be queued again.
DROP TABLE JobAttempts;

DROP TABLE Jobs;

-- The queue of work, one row per try. A try that fails for a reason that may pass ends as Failed, and a new row
-- with the same BaseId and the next Attempt waits as Pending until its NotBefore time.
-- Target is what the job works on, or empty when it works on everything. Errors is a JSON array of text.
CREATE TABLE Jobs (
    Id TEXT PRIMARY KEY,
    BaseId TEXT NOT NULL,
    Type TEXT NOT NULL,
    Lane TEXT NOT NULL,
    Priority INTEGER NOT NULL,
    Status TEXT NOT NULL,
    Target TEXT NOT NULL,
    Attempt INTEGER NOT NULL,
    NotBefore TEXT NULL,
    Errors TEXT NOT NULL,
    CreatedAt TEXT NOT NULL,
    UpdatedAt TEXT NOT NULL,
    StartedAt TEXT NULL,
    FinishedAt TEXT NULL
);

-- The same work is only ever queued once: this is what lets many jobs ask for it without piling it up.
CREATE UNIQUE INDEX UX_Jobs_Active ON Jobs (Type, Target) WHERE Status IN ('Pending', 'Running');

CREATE UNIQUE INDEX UX_Jobs_BaseId_Attempt ON Jobs (BaseId, Attempt);

CREATE INDEX IX_Jobs_Status_Priority_CreatedAt ON Jobs (Status, Priority DESC, CreatedAt);

CREATE INDEX IX_Jobs_UpdatedAt ON Jobs (UpdatedAt DESC);
