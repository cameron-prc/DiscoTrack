-- The queue of work. A job waits as Pending until it is taken, and goes back to Pending with a NotBefore time
-- while it waits to be tried again. Target is what the job works on, or empty when it works on everything.
CREATE TABLE Jobs (
    Id TEXT PRIMARY KEY,
    Type TEXT NOT NULL,
    Lane TEXT NOT NULL,
    Priority INTEGER NOT NULL,
    Status TEXT NOT NULL,
    Target TEXT NOT NULL,
    Attempts INTEGER NOT NULL,
    NotBefore TEXT NULL,
    LastError TEXT NULL,
    CreatedAt TEXT NOT NULL,
    UpdatedAt TEXT NOT NULL,
    StartedAt TEXT NULL,
    FinishedAt TEXT NULL
);

-- The same work is only ever queued once: this is what lets many jobs ask for it without piling it up.
CREATE UNIQUE INDEX UX_Jobs_Active ON Jobs (Type, Target) WHERE Status IN ('Pending', 'Running');

CREATE INDEX IX_Jobs_Status_Priority_CreatedAt ON Jobs (Status, Priority DESC, CreatedAt);

CREATE INDEX IX_Jobs_UpdatedAt ON Jobs (UpdatedAt DESC);
