/*
    UserProfile.MobileNumber and Email had plain UNIQUE constraints, which allow only ONE NULL:
    the second member saved with a blank mobile or email failed with "Violation of UNIQUE KEY".
    Replace them with filtered unique indexes: blanks (NULL) are allowed for any number of members,
    a filled-in mobile / email must still be unique. Safe to run more than once.
*/
SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF EXISTS (SELECT 1 FROM sys.key_constraints WHERE name = 'UK_User_MobileNumber' AND parent_object_id = OBJECT_ID('dbo.UserProfile'))
    ALTER TABLE dbo.UserProfile DROP CONSTRAINT UK_User_MobileNumber;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'UX_UserProfile_MobileNumber' AND object_id = OBJECT_ID('dbo.UserProfile'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_UserProfile_MobileNumber
        ON dbo.UserProfile (MobileNumber) WHERE MobileNumber IS NOT NULL;

IF EXISTS (SELECT 1 FROM sys.key_constraints WHERE name = 'UK_User_Email' AND parent_object_id = OBJECT_ID('dbo.UserProfile'))
    ALTER TABLE dbo.UserProfile DROP CONSTRAINT UK_User_Email;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'UX_UserProfile_Email' AND object_id = OBJECT_ID('dbo.UserProfile'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_UserProfile_Email
        ON dbo.UserProfile (Email) WHERE Email IS NOT NULL;

COMMIT TRANSACTION;
