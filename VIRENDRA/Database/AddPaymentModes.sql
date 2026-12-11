-- Client change #14: wallet / payment request modes CREDIT and FUND TRANSFER.
-- Adds them to TransferType only if missing. Safe to run more than once.
-- Works whether TransferType.Id is an IDENTITY column or a plain INT.
SET NOCOUNT ON;

DECLARE @modes TABLE (Name VARCHAR(50));
INSERT INTO @modes (Name) VALUES ('CREDIT'), ('FUND TRANSFER');

DECLARE @name VARCHAR(50);
DECLARE c CURSOR LOCAL FAST_FORWARD FOR SELECT Name FROM @modes;
OPEN c;
FETCH NEXT FROM c INTO @name;
WHILE @@FETCH_STATUS = 0
BEGIN
    IF NOT EXISTS (SELECT 1 FROM TransferType WHERE UPPER(LTRIM(RTRIM(Name))) = @name)
    BEGIN
        IF COLUMNPROPERTY(OBJECT_ID('TransferType'), 'Id', 'IsIdentity') = 1
            INSERT INTO TransferType (Name) VALUES (@name);
        ELSE
            INSERT INTO TransferType (Id, Name) SELECT ISNULL(MAX(Id), 0) + 1, @name FROM TransferType;
        PRINT 'Added payment mode: ' + @name;
    END
    FETCH NEXT FROM c INTO @name;
END
CLOSE c; DEALLOCATE c;

SELECT Id, Name FROM TransferType ORDER BY Id;
