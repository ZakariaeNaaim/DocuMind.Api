using Microsoft.EntityFrameworkCore;

namespace DocuMind.Api.Data;

public sealed class DatabaseInitializer
{
    private readonly SemaphoreSlim _initializationLock = new(1, 1);
    private volatile bool _initialized;

    public async Task EnsureCreatedAsync(AppDbContext db, CancellationToken cancellationToken)
    {
        if (_initialized)
        {
            return;
        }

        await _initializationLock.WaitAsync(cancellationToken);
        try
        {
            if (_initialized)
            {
                return;
            }

            await db.Database.EnsureCreatedAsync(cancellationToken);
            await db.Database.ExecuteSqlRawAsync(
                """
                IF OBJECT_ID(N'[dbo].[DocumentChunks]', N'U') IS NULL
                BEGIN
                    CREATE TABLE [dbo].[DocumentChunks]
                    (
                        [Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_DocumentChunks] PRIMARY KEY,
                        [SourceTitle] nvarchar(300) NOT NULL,
                        [ChunkIndex] int NOT NULL CONSTRAINT [CK_DocumentChunks_ChunkIndex] CHECK ([ChunkIndex] >= 0),
                        [Content] nvarchar(max) NOT NULL,
                        [CreatedAt] datetime2 NOT NULL CONSTRAINT [DF_DocumentChunks_CreatedAt] DEFAULT SYSUTCDATETIME(),
                        [Embedding] vector(768) NOT NULL
                    );
                END;

                IF COL_LENGTH(N'dbo.DocumentChunks', N'CreatedAt') IS NULL
                BEGIN
                    ALTER TABLE [dbo].[DocumentChunks]
                    ADD [CreatedAt] datetime2 NOT NULL
                        CONSTRAINT [DF_DocumentChunks_CreatedAt] DEFAULT SYSUTCDATETIME();
                END;

                IF NOT EXISTS
                (
                    SELECT 1 FROM sys.check_constraints
                    WHERE [name] = N'CK_DocumentChunks_ChunkIndex'
                      AND [parent_object_id] = OBJECT_ID(N'[dbo].[DocumentChunks]')
                )
                BEGIN
                    ALTER TABLE [dbo].[DocumentChunks]
                    ADD CONSTRAINT [CK_DocumentChunks_ChunkIndex] CHECK ([ChunkIndex] >= 0);
                END;

                IF EXISTS
                (
                    SELECT 1 FROM sys.columns
                    WHERE [object_id] = OBJECT_ID(N'[dbo].[DocumentChunks]')
                      AND [name] = N'SourceTitle'
                      AND [max_length] = -1
                )
                BEGIN
                    IF EXISTS (SELECT 1 FROM [dbo].[DocumentChunks] WHERE LEN([SourceTitle]) > 300)
                    BEGIN
                        THROW 51001, 'Existing source titles exceed the supported 300-character limit.', 1;
                    END;

                    ALTER TABLE [dbo].[DocumentChunks]
                    ALTER COLUMN [SourceTitle] nvarchar(300) NOT NULL;
                END;

                IF NOT EXISTS
                (
                    SELECT 1 FROM sys.indexes
                    WHERE [name] = N'IX_DocumentChunks_SourceTitle_ChunkIndex'
                      AND [object_id] = OBJECT_ID(N'[dbo].[DocumentChunks]')
                )
                BEGIN
                    CREATE INDEX [IX_DocumentChunks_SourceTitle_ChunkIndex]
                    ON [dbo].[DocumentChunks] ([SourceTitle], [ChunkIndex]);
                END;

                IF NOT EXISTS
                (
                    SELECT 1 FROM sys.indexes
                    WHERE [name] = N'IX_DocumentChunks_CreatedAt'
                      AND [object_id] = OBJECT_ID(N'[dbo].[DocumentChunks]')
                )
                BEGIN
                    CREATE INDEX [IX_DocumentChunks_CreatedAt]
                    ON [dbo].[DocumentChunks] ([CreatedAt]);
                END;
                """,
                cancellationToken);

            _initialized = true;
        }
        finally
        {
            _initializationLock.Release();
        }
    }
}
