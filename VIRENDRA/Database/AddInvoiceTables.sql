/*
    Invoice system. Safe to run more than once.

    InvoiceSetting   one row (Id = 1): seller details printed on customer invoices, GST rate, numbering.
    CustomerInvoice  monthly GST tax invoice per customer (only users with a GST number). The amount is
                     the customer's wallet billing of that month (wallet loads: TxnLedger TxnTypeId 4 with
                     AmtTypeId 10 Request / 11 Auto Request / 12 Deposit, minus 9 Withdrawal), GST 18%
                     inclusive. Values and buyer details are frozen when the invoice is issued.
    VendorInvoice    purchase invoices from vendors (ApiSource), uploaded by admin month by month.
*/
IF OBJECT_ID('dbo.InvoiceSetting', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.InvoiceSetting
    (
        Id            INT            NOT NULL CONSTRAINT PK_InvoiceSetting PRIMARY KEY,
        CompanyName   NVARCHAR(200)  NULL,
        GSTIN         VARCHAR(15)    NULL,
        PAN           VARCHAR(10)    NULL,
        Address       NVARCHAR(500)  NULL,
        StateName     NVARCHAR(100)  NULL,
        StateCode     VARCHAR(2)     NULL,
        Phone         VARCHAR(30)    NULL,
        Email         VARCHAR(150)   NULL,
        SacCode       VARCHAR(10)    NULL,
        ItemName      NVARCHAR(200)  NULL,
        GstRate       DECIMAL(5,2)   NOT NULL CONSTRAINT DF_InvoiceSetting_Rate DEFAULT (18),
        InvoicePrefix VARCHAR(20)    NOT NULL CONSTRAINT DF_InvoiceSetting_Prefix DEFAULT ('INV'),
        BankDetails   NVARCHAR(500)  NULL,
        Terms         NVARCHAR(1000) NULL,
        UpdatedDate   DATETIME2      NULL,
        UpdatedById   INT            NULL
    );
    INSERT INTO dbo.InvoiceSetting (Id, ItemName, GstRate, InvoicePrefix, Terms)
    VALUES (1, N'Wallet balance / recharge service', 18, 'INV',
            N'This is a computer generated invoice and does not need a signature.');
END
GO

IF OBJECT_ID('dbo.CustomerInvoice', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.CustomerInvoice
    (
        Id             INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_CustomerInvoice PRIMARY KEY,
        InvoiceNo      VARCHAR(40)    NOT NULL,
        UserId         INT            NOT NULL,
        InvMonth       DATE           NOT NULL,      -- first day of the billed month
        InvoiceDate    DATE           NOT NULL,
        GrossAmount    DECIMAL(18,2)  NOT NULL,      -- wallet billing (GST inclusive)
        TaxableAmount  DECIMAL(18,2)  NOT NULL,
        GstRate        DECIMAL(5,2)   NOT NULL,
        CGST           DECIMAL(18,2)  NOT NULL CONSTRAINT DF_CustomerInvoice_CGST DEFAULT (0),
        SGST           DECIMAL(18,2)  NOT NULL CONSTRAINT DF_CustomerInvoice_SGST DEFAULT (0),
        IGST           DECIMAL(18,2)  NOT NULL CONSTRAINT DF_CustomerInvoice_IGST DEFAULT (0),
        TotalAmount    DECIMAL(18,2)  NOT NULL,
        LoadCount      INT            NOT NULL CONSTRAINT DF_CustomerInvoice_Loads DEFAULT (0),
        BuyerName      NVARCHAR(200)  NULL,
        BuyerGSTIN     VARCHAR(15)    NOT NULL,
        BuyerAddress   NVARCHAR(500)  NULL,
        BuyerStateCode VARCHAR(2)     NULL,
        IsCancelled    BIT            NOT NULL CONSTRAINT DF_CustomerInvoice_Cancelled DEFAULT (0),
        AddedDate      DATETIME2      NOT NULL CONSTRAINT DF_CustomerInvoice_Added DEFAULT (GETDATE()),
        AddedById      INT            NULL,
        CancelledDate  DATETIME2      NULL,
        CancelledById  INT            NULL
    );
    CREATE UNIQUE INDEX UX_CustomerInvoice_No ON dbo.CustomerInvoice (InvoiceNo);
    -- one live invoice per customer per month (a cancelled one may be re-issued)
    CREATE UNIQUE INDEX UX_CustomerInvoice_UserMonth ON dbo.CustomerInvoice (UserId, InvMonth) WHERE IsCancelled = 0;
END
GO

IF OBJECT_ID('dbo.VendorInvoice', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.VendorInvoice
    (
        Id            INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_VendorInvoice PRIMARY KEY,
        ApiId         INT            NOT NULL,       -- ApiSource (vendor)
        InvMonth      DATE           NOT NULL,       -- first day of the month it covers
        InvoiceNo     NVARCHAR(60)   NULL,
        InvoiceDate   DATE           NULL,
        TaxableAmount DECIMAL(18,2)  NULL,
        GstAmount     DECIMAL(18,2)  NULL,
        TotalAmount   DECIMAL(18,2)  NULL,
        FileName      VARCHAR(60)    NOT NULL,       -- stored name under App_Data/VendorInvoices
        OriginalName  NVARCHAR(200)  NULL,
        Remark        NVARCHAR(500)  NULL,
        AddedDate     DATETIME2      NOT NULL CONSTRAINT DF_VendorInvoice_Added DEFAULT (GETDATE()),
        AddedById     INT            NULL
    );
    CREATE INDEX IX_VendorInvoice_Month ON dbo.VendorInvoice (InvMonth, ApiId);
END
GO
