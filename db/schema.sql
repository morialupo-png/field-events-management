IF OBJECT_ID(N'[__EFMigrationsHistory]') IS NULL
BEGIN
    CREATE TABLE [__EFMigrationsHistory] (
        [MigrationId] nvarchar(150) NOT NULL,
        [ProductVersion] nvarchar(32) NOT NULL,
        CONSTRAINT [PK___EFMigrationsHistory] PRIMARY KEY ([MigrationId])
    );
END;
GO

BEGIN TRANSACTION;
CREATE TABLE [Users] (
    [Id] uniqueidentifier NOT NULL,
    [UserName] nvarchar(100) NOT NULL,
    [DisplayName] nvarchar(200) NOT NULL,
    [Role] nvarchar(16) NOT NULL,
    [IsActive] bit NOT NULL,
    [PasswordHash] nvarchar(500) NULL,
    CONSTRAINT [PK_Users] PRIMARY KEY ([Id])
);

CREATE TABLE [Events] (
    [Id] uniqueidentifier NOT NULL,
    [IngestionId] uniqueidentifier NOT NULL,
    [SourceId] nvarchar(100) NOT NULL,
    [ExternalId] nvarchar(100) NULL,
    [Title] nvarchar(200) NOT NULL,
    [Description] nvarchar(2000) NULL,
    [Latitude] float NULL,
    [Longitude] float NULL,
    [Priority] int NOT NULL,
    [Status] nvarchar(32) NOT NULL,
    [AssignedTechnicianId] uniqueidentifier NULL,
    [OccurredAt] datetimeoffset NOT NULL,
    [CreatedAt] datetimeoffset NOT NULL,
    [UpdatedAt] datetimeoffset NOT NULL,
    [ConcurrencyStamp] uniqueidentifier NOT NULL,
    CONSTRAINT [PK_Events] PRIMARY KEY ([Id]),
    CONSTRAINT [FK_Events_Users_AssignedTechnicianId] FOREIGN KEY ([AssignedTechnicianId]) REFERENCES [Users] ([Id]) ON DELETE NO ACTION
);

CREATE TABLE [PushSubscriptions] (
    [Id] uniqueidentifier NOT NULL,
    [UserId] uniqueidentifier NOT NULL,
    [Endpoint] nvarchar(800) NOT NULL,
    [P256dh] nvarchar(200) NOT NULL,
    [Auth] nvarchar(100) NOT NULL,
    [CreatedAt] datetimeoffset NOT NULL,
    CONSTRAINT [PK_PushSubscriptions] PRIMARY KEY ([Id]),
    CONSTRAINT [FK_PushSubscriptions_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [Users] ([Id]) ON DELETE CASCADE
);

CREATE TABLE [EventComments] (
    [Id] uniqueidentifier NOT NULL,
    [EventId] uniqueidentifier NOT NULL,
    [AuthorUserId] uniqueidentifier NOT NULL,
    [Text] nvarchar(2000) NOT NULL,
    [CreatedAt] datetimeoffset NOT NULL,
    CONSTRAINT [PK_EventComments] PRIMARY KEY ([Id]),
    CONSTRAINT [FK_EventComments_Events_EventId] FOREIGN KEY ([EventId]) REFERENCES [Events] ([Id]) ON DELETE CASCADE,
    CONSTRAINT [FK_EventComments_Users_AuthorUserId] FOREIGN KEY ([AuthorUserId]) REFERENCES [Users] ([Id]) ON DELETE NO ACTION
);

CREATE TABLE [EventStatusHistory] (
    [Id] uniqueidentifier NOT NULL,
    [EventId] uniqueidentifier NOT NULL,
    [FromStatus] nvarchar(32) NULL,
    [ToStatus] nvarchar(32) NOT NULL,
    [Trigger] nvarchar(32) NULL,
    [ChangedByUserId] uniqueidentifier NULL,
    [ChangedAt] datetimeoffset NOT NULL,
    [AssignedTechnicianId] uniqueidentifier NULL,
    [Note] nvarchar(1000) NULL,
    CONSTRAINT [PK_EventStatusHistory] PRIMARY KEY ([Id]),
    CONSTRAINT [FK_EventStatusHistory_Events_EventId] FOREIGN KEY ([EventId]) REFERENCES [Events] ([Id]) ON DELETE CASCADE,
    CONSTRAINT [FK_EventStatusHistory_Users_ChangedByUserId] FOREIGN KEY ([ChangedByUserId]) REFERENCES [Users] ([Id]) ON DELETE NO ACTION
);

CREATE INDEX [IX_EventComments_AuthorUserId] ON [EventComments] ([AuthorUserId]);

CREATE INDEX [IX_EventComments_EventId_CreatedAt] ON [EventComments] ([EventId], [CreatedAt]);

CREATE INDEX [IX_Events_AssignedTechnicianId_Status] ON [Events] ([AssignedTechnicianId], [Status]);

CREATE UNIQUE INDEX [IX_Events_IngestionId] ON [Events] ([IngestionId]);

CREATE INDEX [IX_Events_Status] ON [Events] ([Status]);

CREATE INDEX [IX_EventStatusHistory_ChangedByUserId] ON [EventStatusHistory] ([ChangedByUserId]);

CREATE INDEX [IX_EventStatusHistory_EventId_ChangedAt] ON [EventStatusHistory] ([EventId], [ChangedAt]);

CREATE UNIQUE INDEX [IX_PushSubscriptions_Endpoint] ON [PushSubscriptions] ([Endpoint]);

CREATE INDEX [IX_PushSubscriptions_UserId] ON [PushSubscriptions] ([UserId]);

CREATE INDEX [IX_Users_Role] ON [Users] ([Role]);

CREATE UNIQUE INDEX [IX_Users_UserName] ON [Users] ([UserName]);

INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
VALUES (N'20261130133150_InitialCreate', N'10.0.15');

COMMIT;
GO

BEGIN TRANSACTION;
CREATE UNIQUE INDEX [IX_Events_SourceId_ExternalId] ON [Events] ([SourceId], [ExternalId]) WHERE [ExternalId] IS NOT NULL;

INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
VALUES (N'20261202221325_SourceEventUniqueness', N'10.0.15');

COMMIT;
GO

