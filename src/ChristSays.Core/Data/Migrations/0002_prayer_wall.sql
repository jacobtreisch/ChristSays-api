-- The prayer wall: short prayer requests anyone signed in can see, with a "Praying" tap and no comments.
-- Apple requires apps with posts from users to let people report posts and block users, and to act on
-- reports, so those are here from the start.

CREATE TABLE WallPosts (
    PostId            uuid         NOT NULL CONSTRAINT PK_WallPosts PRIMARY KEY,
    UserId            uuid         NOT NULL REFERENCES Users (UserId) ON DELETE CASCADE,
    Body              text         NOT NULL,
    Anonymous         boolean      NOT NULL DEFAULT false,
    PrayingCount      int          NOT NULL DEFAULT 0,
    ReportCount       int          NOT NULL DEFAULT 0,
    CreatedAt         timestamptz  NOT NULL DEFAULT now(),
    -- Set when enough people report it, or by an admin. Hidden posts drop off the wall for everyone but the author.
    HiddenAt          timestamptz  NULL,
    -- Set by an admin who looked at a reported post and kept it; later reports don't hide it again.
    ReviewedAt        timestamptz  NULL
);
CREATE INDEX IX_WallPosts_Recent ON WallPosts (CreatedAt DESC) WHERE HiddenAt IS NULL;
CREATE INDEX IX_WallPosts_User ON WallPosts (UserId, CreatedAt DESC);

-- One "Praying" per person per post.
CREATE TABLE WallPraying (
    PostId            uuid         NOT NULL REFERENCES WallPosts (PostId) ON DELETE CASCADE,
    UserId            uuid         NOT NULL REFERENCES Users (UserId) ON DELETE CASCADE,
    CreatedAt         timestamptz  NOT NULL DEFAULT now(),
    CONSTRAINT PK_WallPraying PRIMARY KEY (PostId, UserId)
);
CREATE INDEX IX_WallPraying_User ON WallPraying (UserId);

-- One report per person per post. A post someone reported is hidden from them straight away.
CREATE TABLE WallReports (
    PostId            uuid         NOT NULL REFERENCES WallPosts (PostId) ON DELETE CASCADE,
    ReporterId        uuid         NOT NULL REFERENCES Users (UserId) ON DELETE CASCADE,
    Reason            text         NOT NULL,
    CreatedAt         timestamptz  NOT NULL DEFAULT now(),
    CONSTRAINT PK_WallReports PRIMARY KEY (PostId, ReporterId)
);
CREATE INDEX IX_WallReports_Reporter ON WallReports (ReporterId);

-- Blocking hides everything between two people on the wall, both ways. Label is what the blocker saw
-- (the author's name, or "Anonymous"), so the block list never reveals who wrote an anonymous post.
CREATE TABLE UserBlocks (
    BlockId           uuid         NOT NULL CONSTRAINT PK_UserBlocks PRIMARY KEY,
    BlockerId         uuid         NOT NULL REFERENCES Users (UserId) ON DELETE CASCADE,
    BlockedId         uuid         NOT NULL REFERENCES Users (UserId) ON DELETE CASCADE,
    Label             text         NOT NULL,
    CreatedAt         timestamptz  NOT NULL DEFAULT now()
);
CREATE UNIQUE INDEX UX_UserBlocks_Pair ON UserBlocks (BlockerId, BlockedId);
CREATE INDEX IX_UserBlocks_Blocked ON UserBlocks (BlockedId);
