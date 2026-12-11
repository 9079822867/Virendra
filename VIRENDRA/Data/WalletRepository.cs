using System;
using System.Collections.Generic;
using System.Configuration;
using System.Data;
using System.Data.SqlClient;
using System.Linq;
using Dapper;
using VIRENDRA.Models;

namespace VIRENDRA.Data
{
    public class WalletRepository : IWalletRepository
    {
        private readonly string _connectionString;

        public WalletRepository()
        {
            _connectionString = ConfigurationManager.ConnectionStrings["sqlconn"]?.ConnectionString
                ?? throw new ConfigurationErrorsException("sqlconn connection string is missing in Web.config");
        }

        public List<BankAccount> GetAllBankAccounts()
        {
            using (var conn = new SqlConnection(_connectionString))
                return conn.Query<BankAccount>(@"
                    SELECT b.Id, b.BankName, b.AccountNo, b.HolderName, b.IFSCCode,
                           b.UpiAdress, b.BranchName, b.BranchAddress,
                           b.BlockAmount, b.AccountTypeId, b.UserId, b.ApiId,
                           b.Remark, b.AddedById, b.AddedDate, b.BlockUser, b.ImageUrl
                    FROM BankAccount b
                    ORDER BY b.BankName"
                ).ToList();
        }

        public BankAccount GetBankAccountById(int id)
        {
            using (var conn = new SqlConnection(_connectionString))
                return conn.QueryFirstOrDefault<BankAccount>(@"
                    SELECT Id, BankName, AccountNo, HolderName, IFSCCode,
                           UpiAdress, BranchName, BranchAddress,
                           BlockAmount, AccountTypeId, UserId, ApiId,
                           Remark, AddedById, AddedDate, UpdatedById, UpdatedDate,
                           BlockUser, ImageUrl
                    FROM BankAccount WHERE Id = @Id",
                    new { Id = id });
        }

        public int CreateBankAccount(BankAccount bank)
        {
            const string sql = @"
                INSERT INTO BankAccount
                    (BankName, AccountNo, HolderName, IFSCCode, UpiAdress,
                     BranchName, BranchAddress, BlockAmount, AccountTypeId,
                     Remark, AddedById, AddedDate, BlockUser)
                VALUES
                    (@BankName, @AccountNo, @HolderName, @IFSCCode, @UpiAdress,
                     @BranchName, @BranchAddress, @BlockAmount, @AccountTypeId,
                     @Remark, @AddedById, GETDATE(), @BlockUser);
                SELECT CAST(SCOPE_IDENTITY() AS INT);";

            using (var conn = new SqlConnection(_connectionString))
                return conn.ExecuteScalar<int>(sql, bank);
        }

        public void UpdateBankAccount(BankAccount bank)
        {
            const string sql = @"
                UPDATE BankAccount SET
                    BankName=@BankName, AccountNo=@AccountNo, HolderName=@HolderName,
                    IFSCCode=@IFSCCode, UpiAdress=@UpiAdress,
                    BranchName=@BranchName, BranchAddress=@BranchAddress,
                    BlockAmount=@BlockAmount, AccountTypeId=@AccountTypeId,
                    Remark=@Remark, UpdatedById=@UpdatedById, UpdatedDate=GETDATE(),
                    BlockUser=@BlockUser
                WHERE Id=@Id";

            using (var conn = new SqlConnection(_connectionString))
                conn.Execute(sql, bank);
        }

        public void DeleteBankAccount(int id)
        {
            using (var conn = new SqlConnection(_connectionString))
                conn.Execute("DELETE FROM BankAccount WHERE Id = @Id", new { Id = id });
        }

        public void ToggleBlockUser(int id, bool blockUser)
        {
            // blockUser=true means "block the account" → store NULL (empty = Blocked in UI)
            // blockUser=false means "activate the account" → store "Yes" (non-empty = Active in UI)
            var value = blockUser ? (string)null : "Yes";
            using (var conn = new SqlConnection(_connectionString))
                conn.Execute("UPDATE BankAccount SET BlockUser = @BlockUser WHERE Id = @Id",
                    new { Id = id, BlockUser = value });
        }

        public (bool Success, string Error, string Log) AddMoney(WalletRequest req)
        {
            // Map TransferType string → TrTypeId int for the SP
            int trTypeId;
            var fromTable = GetTransferTypes().FirstOrDefault(t =>
                string.Equals(t.Name, req.TransferType, StringComparison.OrdinalIgnoreCase));
            if (fromTable != null) trTypeId = fromTable.Id;
            else switch (req.TransferType?.ToUpper())
            {
                case "IMPS":   trTypeId = 1; break;
                case "NEFT":   trTypeId = 2; break;
                case "RTGS":   trTypeId = 3; break;
                case "UPI":    trTypeId = 4; break;
                case "CASH":   trTypeId = 5; break;
                case "CHEQUE": trTypeId = 6; break;
                default:       trTypeId = 1; break;
            }

            var p = new DynamicParameters();
            p.Add("@IsPullOut",      req.IsPullOut ? "Yes" : "No");
            p.Add("@IsDebit",        req.IsDebit   ? "Yes" : "No");
            p.Add("@IsCredit",       req.IsCredit  ? "Yes" : "No");
            p.Add("@UserId",         req.UserId);
            p.Add("@Amount",         req.Amount);
            p.Add("@Remark",         req.Comment);          // Remark alias → Comment column
            p.Add("@AddedById",      req.AddedById ?? 0);
            p.Add("@WRID",           req.Chequeno);          // Wallet Request ID = ref/cheque no
            p.Add("@IsCreditClear",  "0");
            p.Add("@TrTypeId",       trTypeId);
            p.Add("@BankAccountId",  req.BankAccountId ?? 0);
            p.Add("@gateWay",        1);
            p.Add("@ChequeNo",       req.Chequeno);
            p.Add("@PaymentDate",    req.PaymentDate);
            p.Add("@error", dbType: DbType.String, direction: ParameterDirection.Output, size: 100);
            p.Add("@Log",   dbType: DbType.String, direction: ParameterDirection.Output, size: 250);

            using (var conn = new SqlConnection(_connectionString))
                conn.Execute("sp_AddUserWallet", p, commandType: CommandType.StoredProcedure);

            var error   = p.Get<string>("@error") ?? "0";
            var log     = p.Get<string>("@Log")   ?? string.Empty;
            // 0 = added, 7 = added with credit, 6 = outstanding debited — all successes
            var success = string.IsNullOrWhiteSpace(error) || error == "0" || error == "6" || error == "7";

            return (success, error, log);
        }

        public List<WalletRequest> GetTransactions(int? userId = null, int? statusId = null)
        {
            const string sql = @"
                SELECT w.Id, w.UserId, w.Amount, w.TxnTypeId, w.AmtTypeId, w.StatusId,
                       w.Chequeno, w.PaymentRemark, w.Comment, w.TrTypeId,
                       w.BankAccountId, w.PaymentDate, w.AddedDate, w.AddedById,
                       w.UpdatedDate, w.UpdatedById,
                       CONCAT(COALESCE(NULLIF(LTRIM(RTRIM(up.FullName)), ''), u.Username), CASE WHEN NULLIF(LTRIM(RTRIM(up.ORGName)), '') IS NULL THEN '' ELSE ' - ' + LTRIM(RTRIM(up.ORGName)) END, ' - ', u.Id) AS UserName,
                       b.HolderName AS BankAccountName,
                       COALESCE(NULLIF(LTRIM(RTRIM(b.BankName)), ''), NULLIF(LTRIM(RTRIM(w.Bankname)), '')) AS BankDisplayName,
                       tt.Name AS TransferTypeName,
                       ISNULL(u.UserOutStandingBal, 0) AS UserOutstanding
                FROM WalletRequest w
                LEFT JOIN [User] u ON u.Id = w.UserId
                OUTER APPLY (SELECT TOP 1 p.FullName, p.ORGName FROM UserProfile p WHERE p.UserId = u.Id) up
                LEFT JOIN BankAccount b ON b.Id = w.BankAccountId
                LEFT JOIN TransferType tt ON tt.Id = w.TrTypeId
                WHERE (@UserId   IS NULL OR w.UserId   = @UserId)
                  AND (@StatusId IS NULL OR w.StatusId = @StatusId)
                ORDER BY w.AddedDate DESC";

            using (var conn = new SqlConnection(_connectionString))
                return conn.Query<WalletRequest>(sql, new { UserId = userId, StatusId = statusId }).ToList();
        }

        /// <summary>Payment modes from the TransferType table (IMPS, NEFT, ..., CREDIT, FUND TRANSFER).</summary>
        public List<LookupItem> GetTransferTypes()
        {
            using (var conn = new SqlConnection(_connectionString))
                return conn.Query<LookupItem>("SELECT Id, Name FROM TransferType ORDER BY Id").ToList();
        }

        public WalletRequest GetWalletRequestById(int id)
        {
            const string sql = @"
                SELECT w.Id, w.UserId, w.Amount, w.TxnTypeId, w.AmtTypeId, w.StatusId,
                       w.Chequeno, w.PaymentRemark, w.Comment, w.TrTypeId,
                       w.BankAccountId, w.PaymentDate, w.AddedDate, w.AddedById,
                       w.UpdatedDate, w.UpdatedById,
                       CONCAT(COALESCE(NULLIF(LTRIM(RTRIM(up.FullName)), ''), u.Username), CASE WHEN NULLIF(LTRIM(RTRIM(up.ORGName)), '') IS NULL THEN '' ELSE ' - ' + LTRIM(RTRIM(up.ORGName)) END, ' - ', u.Id) AS UserName,
                       b.HolderName AS BankAccountName,
                       COALESCE(NULLIF(LTRIM(RTRIM(b.BankName)), ''), NULLIF(LTRIM(RTRIM(w.Bankname)), '')) AS BankDisplayName,
                       tt.Name AS TransferTypeName
                FROM WalletRequest w
                LEFT JOIN [User] u ON u.Id = w.UserId
                OUTER APPLY (SELECT TOP 1 p.FullName, p.ORGName FROM UserProfile p WHERE p.UserId = u.Id) up
                LEFT JOIN BankAccount b ON b.Id = w.BankAccountId
                LEFT JOIN TransferType tt ON tt.Id = w.TrTypeId
                WHERE w.Id = @Id";

            using (var conn = new SqlConnection(_connectionString))
                return conn.QueryFirstOrDefault<WalletRequest>(sql, new { Id = id });
        }

        public void UpdateWalletRequest(WalletRequest req)
        {
            const string sql = @"
                UPDATE WalletRequest SET
                    UserId        = @UserId,
                    Amount        = @Amount,
                    BankAccountId = @BankAccountId,
                    Chequeno      = @Chequeno,
                    PaymentRemark = @PaymentRemark,
                    Comment       = @Comment,
                    PaymentDate   = @PaymentDate,
                    TrTypeId      = COALESCE((SELECT TOP 1 Id FROM TransferType WHERE Name = @TransferType), CASE @TransferType
                                        WHEN 'IMPS'   THEN 1
                                        WHEN 'NEFT'   THEN 2
                                        WHEN 'RTGS'   THEN 3
                                        WHEN 'UPI'    THEN 4
                                        WHEN 'Cash'   THEN 5
                                        WHEN 'Cheque' THEN 6
                                        ELSE TrTypeId END),
                    AmtTypeId     = CASE WHEN @WalletType = 'BillPayment' THEN 2 ELSE 1 END,
                    TxnTypeId     = CASE WHEN @IsCredit = 1 THEN 1
                                         WHEN @IsDebit  = 1 THEN 2
                                         ELSE TxnTypeId END,
                    UpdatedDate   = GETDATE(),
                    UpdatedById   = @UpdatedById
                WHERE Id = @Id";

            using (var conn = new SqlConnection(_connectionString))
                conn.Execute(sql, new
                {
                    req.Id,
                    req.UserId,
                    req.Amount,
                    req.BankAccountId,
                    req.Chequeno,
                    req.PaymentRemark,
                    req.Comment,
                    req.PaymentDate,
                    req.TransferType,
                    req.WalletType,
                    req.IsCredit,
                    req.IsDebit,
                    req.UpdatedById
                });
        }

        public void DeleteWalletRequest(int id)
        {
            using (var conn = new SqlConnection(_connectionString))
                conn.Execute("DELETE FROM WalletRequest WHERE Id = @Id", new { Id = id });
        }

        /// <summary>
        /// Approves a held request through sp_AddUserWallet (IsPullOut = 'Approve'): the SP credits
        /// the user's TxnLedger (+ package flat commission) and sets the request to 6 = Approved.
        /// SP error codes: 2 duplicate cheque/ref, 3 not on hold (already approved), 4 already in ledger.
        /// </summary>
        public (bool Success, string Error) ApproveRequest(int id, int approvedById, string remark = null)
        {
            var req = GetWalletRequestById(id);
            if (req == null) return (false, "Request not found.");
            if (req.StatusId == 6) return (false, "Request is already approved.");
            if (req.StatusId == 7) return (false, "Request is rejected.");

            var p = new DynamicParameters();
            p.Add("@IsPullOut",     "Approve");
            p.Add("@IsDebit",       "No");
            p.Add("@IsCredit",      "No");
            p.Add("@UserId",        req.UserId);
            p.Add("@Amount",        req.Amount);
            p.Add("@Remark",        remark ?? req.Comment ?? "Approved");
            p.Add("@AddedById",     approvedById);
            p.Add("@WRID",          id.ToString());
            p.Add("@IsCreditClear", "0");
            p.Add("@TrTypeId",      req.TrTypeId ?? 1);
            p.Add("@BankAccountId", req.BankAccountId ?? 0);
            p.Add("@gateWay",       1);
            p.Add("@ChequeNo",      req.Chequeno);
            p.Add("@PaymentDate",   req.PaymentDate);
            p.Add("@error", dbType: DbType.String, direction: ParameterDirection.Output, size: 100);
            p.Add("@Log",   dbType: DbType.String, direction: ParameterDirection.Output, size: 250);

            using (var conn = new SqlConnection(_connectionString))
                conn.Execute("sp_AddUserWallet", p, commandType: CommandType.StoredProcedure);

            string error = p.Get<string>("@error") ?? "0";
            switch (error)
            {
                case "0":
                    // Admin's remark on approve: shown to the user in My Requests
                    if (!string.IsNullOrWhiteSpace(remark))
                        using (var conn = new SqlConnection(_connectionString))
                            conn.Execute("UPDATE WalletRequest SET Comment = @C WHERE Id = @Id", new { Id = id, C = remark });
                    return (true, null);
                case "2": return (false, "Duplicate cheque/ref number.");
                case "3": return (false, "Only requests on Hold can be approved (or it is already approved).");
                case "4": return (false, "This request is already credited in the ledger.");
                default:  return (false, "Approve failed (" + error + ").");
            }
        }

        /// <summary>
        /// "Credit clear": the user's payment request pays back their credit (udhaar) instead of adding
        /// wallet balance. Claims the request (status → 6 Approved), then debits TxnLedgerCredit through
        /// sp_AddUserWallet (IsDebit = 'Yes', error 6 = done, 5 = outstanding too low). On failure the
        /// request goes back to its old status.
        /// </summary>
        public (bool Success, string Error) ClearCredit(int id, int approvedById, string remark = null)
        {
            var req = GetWalletRequestById(id);
            if (req == null) return (false, "Request not found.");
            if (req.StatusId == 6) return (false, "Request is already approved.");
            if (req.StatusId == 7) return (false, "Request is rejected.");

            using (var conn = new SqlConnection(_connectionString))
            {
                decimal outstanding = conn.ExecuteScalar<decimal?>(
                    "SELECT ISNULL(UserOutStandingBal, 0) FROM [User] WHERE Id = @Id", new { Id = req.UserId }) ?? 0m;
                if (outstanding <= 0)
                    return (false, "This user has no credit (outstanding) to clear.");
                if (req.Amount > outstanding)
                    return (false, "Request amount " + req.Amount.ToString("0.00") + " is more than the user's outstanding "
                                   + outstanding.ToString("0.00") + ". Approve it normally, or edit the amount.");

                string adminNote = remark ?? req.Comment;
                string note = "Credit clear: WR" + id + (string.IsNullOrWhiteSpace(adminNote) ? "" : " - " + adminNote.Trim());
                if (note.Length > 200) note = note.Substring(0, 200);

                int claimed = conn.Execute(@"
                    UPDATE WalletRequest
                    SET StatusId = 6, Comment = @Note, UpdatedById = @By, UpdatedDate = GETDATE()
                    WHERE Id = @Id AND ISNULL(StatusId, 3) IN (3, 5)",
                    new { Id = id, Note = note, By = approvedById });
                if (claimed == 0) return (false, "Request is no longer pending.");

                var p = new DynamicParameters();
                p.Add("@IsPullOut",     "CreditClear");   // not Yes/No/Approve → the IsDebit branch runs
                p.Add("@IsDebit",       "Yes");
                p.Add("@IsCredit",      "No");
                p.Add("@UserId",        req.UserId);
                p.Add("@Amount",        req.Amount);
                p.Add("@Remark",        note);
                p.Add("@AddedById",     approvedById);
                p.Add("@WRID",          id.ToString());
                p.Add("@IsCreditClear", "1");
                p.Add("@TrTypeId",      req.TrTypeId ?? 1);
                p.Add("@BankAccountId", req.BankAccountId ?? 0);
                p.Add("@gateWay",       1);
                p.Add("@ChequeNo",      req.Chequeno);
                p.Add("@PaymentDate",   req.PaymentDate);
                p.Add("@error", dbType: DbType.String, direction: ParameterDirection.Output, size: 100);
                p.Add("@Log",   dbType: DbType.String, direction: ParameterDirection.Output, size: 250);

                string error;
                try
                {
                    conn.Execute("sp_AddUserWallet", p, commandType: CommandType.StoredProcedure);
                    error = p.Get<string>("@error") ?? "";
                }
                catch
                {
                    RestoreStatus(conn, id, req.StatusId);
                    throw;
                }

                if (error == "6") return (true, null);

                RestoreStatus(conn, id, req.StatusId);
                return (false, error == "5"
                    ? "User's outstanding is lower than the amount; nothing was changed."
                    : "Credit clear failed (" + error + "); nothing was changed.");
            }
        }

        private static void RestoreStatus(SqlConnection conn, int id, int? oldStatus)
            => conn.Execute("UPDATE WalletRequest SET StatusId = @S WHERE Id = @Id", new { Id = id, S = oldStatus });

        public void UpdateRequestStatus(int id, int statusId, int updatedById, string comment = null)
        {
            using (var conn = new SqlConnection(_connectionString))
                conn.Execute(@"UPDATE WalletRequest
                               SET StatusId = @StatusId, UpdatedDate = GETDATE(), UpdatedById = @UpdatedById,
                                   Comment = ISNULL(@Comment, Comment)
                               WHERE Id = @Id",
                    new { Id = id, StatusId = statusId, UpdatedById = updatedById, Comment = comment });
        }
    }
}
