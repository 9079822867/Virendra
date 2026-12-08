-- Client item #17: Balance Sheet.
-- Bank closing balances are entered by the admin (the portal does not track bank transactions),
-- and extra expenses (server payment, salary, rent, ...) are recorded here. Safe to re-run.

-- One closing balance per bank account per day; the sheet uses the latest entry on or before its date.
IF OBJECT_ID('BankClosingBalance', 'U') IS NULL
BEGIN
    CREATE TABLE BankClosingBalance
    (
        Id            INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_BankClosingBalance PRIMARY KEY,
        BankAccountId INT            NOT NULL CONSTRAINT FK_BankClosingBalance_BankAccount REFERENCES BankAccount(Id),
        BalDate       DATE           NOT NULL,
        ClosingBal    DECIMAL(18, 2) NOT NULL,
        Remark        NVARCHAR(200)  NULL,
        AddedById     INT            NULL,
        AddedDate     DATETIME2      NOT NULL CONSTRAINT DF_BankClosingBalance_AddedDate DEFAULT (GETDATE()),
        UpdatedById   INT            NULL,
        UpdatedDate   DATETIME2      NULL,
        CONSTRAINT UQ_BankClosingBalance_Bank_Date UNIQUE (BankAccountId, BalDate)
    );
END
GO

IF OBJECT_ID('ExtraExpense', 'U') IS NULL
BEGIN
    CREATE TABLE ExtraExpense
    (
        Id            INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_ExtraExpense PRIMARY KEY,
        ExpDate       DATE           NOT NULL,
        Category      NVARCHAR(50)   NOT NULL,
        Amount        DECIMAL(18, 2) NOT NULL,
        BankAccountId INT            NULL CONSTRAINT FK_ExtraExpense_BankAccount REFERENCES BankAccount(Id),
        Remark        NVARCHAR(300)  NULL,
        IsDeleted     BIT            NOT NULL CONSTRAINT DF_ExtraExpense_IsDeleted DEFAULT (0),
        AddedById     INT            NULL,
        AddedDate     DATETIME2      NOT NULL CONSTRAINT DF_ExtraExpense_AddedDate DEFAULT (GETDATE()),
        DeletedById   INT            NULL,
        DeletedDate   DATETIME2      NULL
    );
    CREATE INDEX IX_ExtraExpense_ExpDate ON ExtraExpense(ExpDate) WHERE IsDeleted = 0;
END
GO

-- "Closing balance as of a date" reads the last ledger row per user / vendor before that date.
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_TxnLedger_UserId_Id' AND object_id = OBJECT_ID('TxnLedger'))
    CREATE INDEX IX_TxnLedger_UserId_Id ON TxnLedger(UserId, Id) INCLUDE (TxnDate, CL_Bal);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_ApiWalletTxn_ApiId_Id' AND object_id = OBJECT_ID('ApiWalletTxn'))
    CREATE INDEX IX_ApiWalletTxn_ApiId_Id ON ApiWalletTxn(ApiId, Id) INCLUDE (TxnDate, CL_Bal);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_TxnLedgerCredit_UserId_Id' AND object_id = OBJECT_ID('TxnLedgerCredit'))
    CREATE INDEX IX_TxnLedgerCredit_UserId_Id ON TxnLedgerCredit(UserId, Id) INCLUDE (TxnDate, CL_Bal);
GO
