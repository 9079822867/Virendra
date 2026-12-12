/* =====================================================================================
   CleanupForFreshStart.sql  -  clear all transaction data so the portal starts fresh
   =====================================================================================

   WHAT IT CLEARS (always)
     Recharges and their request/response logs, user ledger, vendor (API) wallet ledger,
     credit ledger, bill ledger, wallet / payment requests, complaints, invoices,
     balance-sheet entries (bank closing balances, extra expenses), activity / error /
     SMS / email logs, app sessions, notification read marks, contact enquiries.
     Every user's wallet balance and outstanding is set to 0, and every vendor's
     API balance is set to 0.

   WHAT IT KEEPS
     Users (see @DeleteUsers below), roles, role permissions, operators, circles,
     operator codes, vendors (ApiSource) and their URLs, routing (common / circle /
     block route / stop-route messages), packages, commission and range margin,
     company bank accounts, payment modes, SMS / Email / SEO / Support / Invoice
     settings, notifications and banners, response tags.

   OPTION
     @DeleteUsers = 0  ->  keep every user, only reset balances (default)
     @DeleteUsers = 1  ->  also delete all Retailers and API Users with their profile,
                           KYC and own bank accounts. SuperAdmin, Admin and Support stay.

   SAFETY
     1. TAKE A FULL BACKUP FIRST (SSMS: right-click the database -> Tasks -> Back Up).
     2. The script does nothing until @Confirm is set to 'YES-CLEAR-' + the database name,
        e.g. 'YES-CLEAR-VRECHARGEDB'. It only works on the database it names.
     3. Everything runs in one transaction: if any step fails, nothing is changed.
     4. At the end it prints how many rows were deleted per table and the row count
        of every table left, so you can check.

   AFTER RUNNING
     - Delete the uploaded files too, if users were deleted:  App_Data\Kyc\<userId> folders.
       (App_Data\Logs can also be emptied.)
     - Restart the website (app pool) so in-memory caches are cleared.
   ===================================================================================== */

SET NOCOUNT ON;
SET XACT_ABORT ON;

DECLARE @Confirm     NVARCHAR(200) = N'';   -- <<< set to 'YES-CLEAR-' + DB_NAME() to run
DECLARE @DeleteUsers BIT           = 0;     -- <<< 1 = also delete Retailers and API Users

IF @Confirm <> N'YES-CLEAR-' + DB_NAME()
BEGIN
    DECLARE @db SYSNAME = DB_NAME();
    RAISERROR(N'Not run. Take a backup, then set @Confirm = ''YES-CLEAR-%s'' at the top of the script.', 16, 1, @db);
    RETURN;
END

DECLARE @Report TABLE (Step INT IDENTITY, TableName SYSNAME, RowsDeleted INT, Note NVARCHAR(200));
DECLARE @t NVARCHAR(300), @sql NVARCHAR(MAX), @n INT;

-- Transaction tables, cleared completely (child tables first). Missing tables are skipped.
DECLARE @Clear TABLE (Ord INT IDENTITY, TableName SYSNAME);
INSERT INTO @Clear (TableName) VALUES
    (N'RequestResponse'), (N'Complaint'),
    (N'TxnLedger'), (N'TxnLedgerCredit'), (N'BillTxnLedger'), (N'ApiWalletTxn'),
    (N'UserLedger'), (N'WalletTransaction'), (N'RechargeTransaction'),
    (N'Recharge'),
    (N'WalletRequest'),
    (N'CustomerInvoice'), (N'VendorInvoice'),
    (N'BankClosingBalance'), (N'ExtraExpense'),
    (N'ActivityLog'), (N'ExceptionLog'), (N'SmsLog'), (N'EmailLog'),
    (N'UserAppSession'), (N'PortalNotificationRead'), (N'ContactEnquiry');

BEGIN TRY
    BEGIN TRANSACTION;

    -- Foreign keys that are on and trusted are switched off while deleting and checked again
    -- at the end (WITH CHECK), so the database is never left with broken links.
    DECLARE @fk TABLE (Tbl NVARCHAR(300), Fk NVARCHAR(300));
    INSERT INTO @fk (Tbl, Fk)
    SELECT QUOTENAME(SCHEMA_NAME(o.schema_id)) + N'.' + QUOTENAME(o.name), QUOTENAME(f.name)
    FROM sys.foreign_keys f JOIN sys.objects o ON o.object_id = f.parent_object_id
    WHERE f.is_disabled = 0 AND f.is_not_trusted = 0;

    DECLARE @k NVARCHAR(300);
    DECLARE c CURSOR LOCAL FAST_FORWARD FOR SELECT Tbl, Fk FROM @fk;
    OPEN c; FETCH NEXT FROM c INTO @t, @k;
    WHILE @@FETCH_STATUS = 0
    BEGIN
        SET @sql = N'ALTER TABLE ' + @t + N' NOCHECK CONSTRAINT ' + @k + N';';
        EXEC (@sql);
        FETCH NEXT FROM c INTO @t, @k;
    END
    CLOSE c; DEALLOCATE c;

    -- 1. Transaction tables
    DECLARE c2 CURSOR LOCAL FAST_FORWARD FOR SELECT TableName FROM @Clear ORDER BY Ord;
    OPEN c2; FETCH NEXT FROM c2 INTO @t;
    WHILE @@FETCH_STATUS = 0
    BEGIN
        IF OBJECT_ID(N'dbo.' + QUOTENAME(@t), N'U') IS NOT NULL
        BEGIN
            SET @sql = N'DELETE FROM dbo.' + QUOTENAME(@t) + N'; SET @n = @@ROWCOUNT;';
            EXEC sp_executesql @sql, N'@n INT OUTPUT', @n = @n OUTPUT;

            -- Ids start again from 1
            IF @n > 0 AND OBJECTPROPERTY(OBJECT_ID(N'dbo.' + QUOTENAME(@t)), 'TableHasIdentity') = 1
            BEGIN
                SET @sql = N'DBCC CHECKIDENT (''dbo.' + QUOTENAME(@t) + N''', RESEED, 0) WITH NO_INFOMSGS;';
                EXEC (@sql);
            END

            INSERT INTO @Report (TableName, RowsDeleted, Note) VALUES (@t, @n, N'cleared');
        END
        ELSE
            INSERT INTO @Report (TableName, RowsDeleted, Note) VALUES (@t, 0, N'table not found - skipped');
        FETCH NEXT FROM c2 INTO @t;
    END
    CLOSE c2; DEALLOCATE c2;

    -- 2. Optional: remove Retailers (4) and API Users (3) with their own data
    IF @DeleteUsers = 1
    BEGIN
        DECLARE @Gone TABLE (Id INT PRIMARY KEY);
        INSERT INTO @Gone (Id) SELECT Id FROM [User] WHERE RoleId IN (3, 4);

        IF OBJECT_ID(N'dbo.UserKycDetail', N'U') IS NOT NULL
        BEGIN
            DELETE FROM UserKycDetail WHERE UserId IN (SELECT Id FROM @Gone);
            INSERT INTO @Report VALUES (N'UserKycDetail', @@ROWCOUNT, N'deleted users only');
        END
        IF OBJECT_ID(N'dbo.UserKyc', N'U') IS NOT NULL
        BEGIN
            DELETE FROM UserKyc WHERE UserId IN (SELECT Id FROM @Gone);
            INSERT INTO @Report VALUES (N'UserKyc', @@ROWCOUNT, N'deleted users only');
        END
        IF OBJECT_ID(N'dbo.UserProfile', N'U') IS NOT NULL
        BEGIN
            DELETE FROM UserProfile WHERE UserId IN (SELECT Id FROM @Gone);
            INSERT INTO @Report VALUES (N'UserProfile', @@ROWCOUNT, N'deleted users only');
        END
        -- Users' own bank accounts (company accounts have no UserId and stay)
        IF COL_LENGTH(N'dbo.BankAccount', N'UserId') IS NOT NULL
        BEGIN
            DELETE FROM BankAccount WHERE UserId IN (SELECT Id FROM @Gone);
            INSERT INTO @Report VALUES (N'BankAccount', @@ROWCOUNT, N'deleted users'' own accounts only');
        END

        DELETE FROM [User] WHERE Id IN (SELECT Id FROM @Gone);
        INSERT INTO @Report VALUES (N'User', @@ROWCOUNT, N'Retailers and API Users deleted');
    END

    -- 3. Balances back to zero (users who stay, and every vendor)
    UPDATE [User]
       SET UserBal = 0, UserOutStandingBal = 0, RetryCount = 0, OTP = NULL, ResetCode = NULL;
    INSERT INTO @Report VALUES (N'User', @@ROWCOUNT, N'balance / outstanding set to 0 (rows updated)');

    UPDATE ApiSource SET ApiBal = 0, ActualBal = 0;
    INSERT INTO @Report VALUES (N'ApiSource', @@ROWCOUNT, N'vendor balances set to 0 (rows updated)');

    -- Switch foreign keys back on and check every row (fails -> everything is rolled back)
    DECLARE c3 CURSOR LOCAL FAST_FORWARD FOR SELECT Tbl, Fk FROM @fk;
    OPEN c3; FETCH NEXT FROM c3 INTO @t, @k;
    WHILE @@FETCH_STATUS = 0
    BEGIN
        SET @sql = N'ALTER TABLE ' + @t + N' WITH CHECK CHECK CONSTRAINT ' + @k + N';';
        EXEC (@sql);
        FETCH NEXT FROM c3 INTO @t, @k;
    END
    CLOSE c3; DEALLOCATE c3;

    COMMIT TRANSACTION;
    PRINT N'Done. Database ' + DB_NAME() + N' is clean. Restart the website now.';
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
    DECLARE @msg NVARCHAR(4000) = ERROR_MESSAGE();
    RAISERROR(N'Cleanup FAILED, nothing was changed: %s', 16, 1, @msg);
    RETURN;
END CATCH

-- What was done
SELECT Step, TableName, RowsDeleted AS [Rows], Note FROM @Report ORDER BY Step;

-- Row count of every table now (check nothing important was emptied)
SELECT t.name AS TableName, SUM(p.rows) AS RowsNow
FROM sys.tables t
JOIN sys.partitions p ON p.object_id = t.object_id AND p.index_id IN (0, 1)
GROUP BY t.name
ORDER BY t.name;
