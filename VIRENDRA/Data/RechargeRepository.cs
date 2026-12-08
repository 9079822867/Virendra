using System;
using System.Collections.Generic;
using System.Configuration;
using System.Data;
using System.Data.SqlClient;
using System.Globalization;
using System.Linq;
using Dapper;
using VIRENDRA.Models;

namespace VIRENDRA.Data
{
    public class RechargeRepository : IRechargeRepository
    {
        private readonly string _conn;

        // Recharge.StatusId values (VRECHARGEDB)
        private const int RC_SUCCESS = 1;
        private const int RC_PROCESS = 3;
        private const int RC_FAILED  = 2;

        public RechargeRepository()
        {
            _conn = ConfigurationManager.ConnectionStrings["sqlconn"]?.ConnectionString
                ?? throw new ConfigurationErrorsException("sqlconn missing in Web.config");
        }

        // ── Existing methods ─────────────────────────────────────────────────

        public List<Operator> GetActiveOperators()
        {
            using (var c = new SqlConnection(_conn))
                return c.Query<Operator>(
                    @"SELECT Id, Name , OpCode AS OperatorCode,
                             API1_Id, OpTypeId, IsActive
                      FROM [Operator] WHERE IsActive = 1 ORDER BY Name"
                ).ToList();
        }

        public bool IsOperatorEnabled(int opId)
        {
            using (var c = new SqlConnection(_conn))
                return c.ExecuteScalar<int>(
                    "SELECT COUNT(*) FROM [Operator] WHERE Id = @OpId AND IsActive = 0", new { OpId = opId }) == 0;
        }

        public List<Circle> GetCircles()
        {
            using (var c = new SqlConnection(_conn))
                return c.Query<Circle>(
                    "SELECT Id, CircleName as Name, CircleCode FROM Circle ORDER BY CircleName"
                ).ToList();
        }

        public ApiUrlInfo GetRechargeApiUrl(int opId)
        {
            const string sql = @"
                SELECT TOP 1
                    a.Id        AS ApiId,
                    a.ApiUserId, a.ApiPassword, a.Remark,
                    u.Id        AS UrlId,
                    u.URL       AS Url,
                    ISNULL(u.Method,'GET') AS Method,
                    u.PostData,
                    u.ResType
                FROM [Operator] o
                INNER JOIN ApiSource a ON a.Id = o.API1_Id AND a.IsActive = 1
                INNER JOIN ApiUrl    u ON u.ApiId = a.Id
                INNER JOIN ApiUrlType t ON t.Id = u.UrlTypeId AND t.TypeName = 'RechargeRequest'
                WHERE o.Id = @OpId AND o.IsActive = 1";

            using (var c = new SqlConnection(_conn))
                return c.QueryFirstOrDefault<ApiUrlInfo>(sql, new { OpId = opId });
        }

        public string GetOperatorApiCode(int opId, int apiId, out string extraUrl, out string extraData)
        {
            const string sql = @"
                SELECT TOP 1 OpCode, ExtraUrl, ExtraUrlData
                FROM OperatorCode
                WHERE OpId = @OpId AND ApiId = @ApiId";

            using (var c = new SqlConnection(_conn))
            {
                var row = c.QueryFirstOrDefault(sql, new { OpId = opId, ApiId = apiId });
                if (row != null)
                {
                    extraUrl  = (string)row.ExtraUrl;
                    extraData = (string)row.ExtraUrlData;
                    return (string)row.OpCode;
                }
                var opCode = c.ExecuteScalar<string>(
                    "SELECT OpCode FROM [Operator] WHERE Id = @OpId", new { OpId = opId });
                extraUrl  = null;
                extraData = null;
                return opCode;
            }
        }

        public decimal GetUserBalance(int userId)
        {
            using (var c = new SqlConnection(_conn))
                return c.ExecuteScalar<decimal>(
                    "SELECT ISNULL(UserBal, 0) FROM [User] WHERE Id = @Id", new { Id = userId });
        }

        public (long RecId, long TxnId, decimal OpBal) InsertPendingRecharge(
            int userId, int opId, int circleId, string customerNo,
            decimal amount, byte rcTypeId, string userTxnId, int apiId, int addedById)
        {
            // usp_InsertPendingRecharge (Database\usp_InsertPendingRecharge.sql):
            // Recharge row + TxnLedger debit + UserBal deduction in one transaction.
            var p = new DynamicParameters();
            p.Add("@UserId",     userId);
            p.Add("@OpId",       opId);
            p.Add("@CircleId",   circleId);
            p.Add("@CustomerNo", customerNo);
            p.Add("@Amount",     amount);
            p.Add("@RCTypeId",   rcTypeId);
            p.Add("@UserTxnId",  userTxnId);
            p.Add("@ApiId",      apiId);
            p.Add("@AddedById",  addedById);
            p.Add("@StatusId",   RC_PROCESS);
            p.Add("@RecId",      null, DbType.Int64,   ParameterDirection.Output);
            p.Add("@TxnId",      null, DbType.Int64,   ParameterDirection.Output);
            p.Add("@OpBal",      null, DbType.Decimal, ParameterDirection.Output, precision: 18, scale: 4);
            p.Add("@ErrorCode",  null, DbType.Int32,   ParameterDirection.Output);
            p.Add("@ErrorDesc",  null, DbType.String,  ParameterDirection.Output, 250);

            using (var c = new SqlConnection(_conn))
                c.Execute("usp_InsertPendingRecharge", p, commandType: CommandType.StoredProcedure);

            int errorCode = p.Get<int?>("@ErrorCode") ?? -1;
            if (errorCode != 0)
                throw new InvalidOperationException(p.Get<string>("@ErrorDesc") ?? "Unable to create recharge.");

            return (p.Get<long>("@RecId"), p.Get<long>("@TxnId"), p.Get<decimal>("@OpBal"));
        }

        public void UpdateRechargeSuccess(long recId, string apiTxnId, string statusMsg,
            decimal apiComm, decimal apiBal)
        {
            using (var c = new SqlConnection(_conn))
                c.Execute(@"
                    UPDATE Recharge SET
                        StatusId = @StatusId, ApiTxnId = @ApiTxnId, StatusMsg = @StatusMsg,
                        ResponseTime = GETDATE(), Recharge_Commision = @ApiComm, ApiBal = @ApiBal
                    WHERE Id = @RecId",
                    new { RecId=recId, ApiTxnId=apiTxnId, StatusMsg=statusMsg,
                          ApiComm=apiComm, ApiBal=apiBal, StatusId=RC_SUCCESS });
        }

        public void UpdateRechargeProcess(long recId, string apiTxnId, string statusMsg)
        {
            using (var c = new SqlConnection(_conn))
                c.Execute(@"
                    UPDATE Recharge SET
                        StatusId = @StatusId, ApiTxnId = @ApiTxnId, StatusMsg = @StatusMsg,
                        ResponseTime = GETDATE()
                    WHERE Id = @RecId",
                    new { RecId=recId, ApiTxnId=apiTxnId, StatusMsg=statusMsg, StatusId=RC_PROCESS });
        }

        public void UpdateRechargeFailed(long recId, string statusMsg)
        {
            using (var c = new SqlConnection(_conn))
                c.Execute(@"
                    UPDATE Recharge SET StatusId = @StatusId, StatusMsg = @StatusMsg, ResponseTime = GETDATE()
                    WHERE Id = @RecId",
                    new { RecId=recId, StatusMsg=statusMsg, StatusId=RC_FAILED });
        }

        public long InsertFailedRecharge(int userId, int opId, int circleId, string customerNo, decimal amount,
            string userTxnId, string ourTxnId, string ipAddress, int mediumId, int apiId, string statusMsg)
        {
            // No TxnLedger row and no UserBal change: nothing was debited.
            using (var c = new SqlConnection(_conn))
                return c.ExecuteScalar<long>(@"
                    INSERT INTO Recharge
                        (UserId, ApiId, CustomerNo, OpId, CircleId, Amount, RCTypeId, StatusId,
                         RequestTime, ResponseTime, MediumId, IpAddress, UserTxnId, OurRefTxnId,
                         StatusMsg, Recharge_Commision, ApiComm, cashback)
                    OUTPUT inserted.Id
                    VALUES
                        (@UserId, @ApiId, @CustomerNo, @OpId, @CircleId, @Amount, 1, @StatusId,
                         GETDATE(), GETDATE(), @MediumId, @IpAddress, @UserTxnId, @OurTxnId,
                         @StatusMsg, 0, 0, 0)",
                    new
                    {
                        UserId = userId, ApiId = apiId, CustomerNo = customerNo, OpId = opId,
                        CircleId = circleId > 0 ? circleId : (int?)null, Amount = amount,
                        StatusId = RC_FAILED, MediumId = mediumId, IpAddress = ipAddress,
                        UserTxnId = userTxnId, OurTxnId = ourTxnId,
                        StatusMsg = statusMsg != null && statusMsg.Length > 200 ? statusMsg.Substring(0, 200) : statusMsg
                    });
        }

        /// <summary>
        /// Safety-net refund for a failed recharge. Credits only what is still owed for the recharge
        /// (its debits minus its credits in TxnLedger), so it can never refund twice — e.g. when
        /// usp_UpdateRechargeStatus already refunded. User.UserBal is set by the TxnLedger trigger.
        /// </summary>
        public void InsertRefundLedger(long recId, int userId, string refTxnId,
            decimal opBal, decimal amount, int addedById)
        {
            using (var c = new SqlConnection(_conn))
            {
                c.Open();
                using (var txn = c.BeginTransaction())
                {
                    try
                    {
                        // Lock this recharge's ledger rows so two refunds can't race
                        decimal owed = c.ExecuteScalar<decimal?>(@"
                            SELECT SUM(ISNULL(DB_Amt, 0)) - SUM(ISNULL(CR_Amt, 0))
                            FROM TxnLedger WITH (UPDLOCK, HOLDLOCK)
                            WHERE RecId = @RecId AND UserId = @UserId",
                            new { RecId = recId, UserId = userId }, txn) ?? 0m;

                        decimal refund = Math.Min(amount, owed);
                        if (refund <= 0)
                        {
                            txn.Commit();
                            return;   // already refunded (or nothing was debited)
                        }

                        c.Execute(@"
                            INSERT INTO TxnLedger
                                (RecId, UserId, RefTxnId, TxnDate, OP_Bal, CR_Amt, DB_Amt,
                                 TxnTypeId, AmtTypeId, Remark, AddedById)
                            VALUES
                                (@RecId, @UserId, @RefTxnId, GETDATE(), 0, @CrAmt, 0,   -- OP_Bal: set by tr_TxnLedger_Compute_OPBal
                                 4, 1, @Remark, @AddedById)",
                            new { RecId=recId, UserId=userId, RefTxnId="REF-"+refTxnId,
                                  CrAmt=refund,
                                  Remark="Refund - Recharge Failed - " + refTxnId,
                                  AddedById=addedById }, txn);

                        txn.Commit();
                    }
                    catch
                    {
                        txn.Rollback();
                        throw;
                    }
                }
            }
        }
        public void InsertCommissionLedger(long recId, int userId, string refTxnId,
            decimal opBal, decimal commAmount, int addedById)
        {
            using (var c = new SqlConnection(_conn))
            {
                c.Open();
                using (var txn = c.BeginTransaction())
                {
                    try
                    {
                        decimal currentBal = c.ExecuteScalar<decimal>(
                            "SELECT ISNULL(UserBal, 0) FROM [User] WHERE Id = @Id",
                            new { Id = userId }, txn);

                        c.Execute(@"
                            INSERT INTO TxnLedger
                                (RecId, UserId, RefTxnId, TxnDate, OP_Bal, CR_Amt, DB_Amt,
                                 TxnTypeId, AmtTypeId, Remark, AddedById)
                            VALUES
                                (@RecId, @UserId, @RefTxnId, GETDATE(), @OpBal, @CrAmt, 0,
                                 3, 1, @Remark, @AddedById)",
                            new { RecId=recId, UserId=userId, RefTxnId="COMM-"+refTxnId,
                                  OpBal=currentBal, CrAmt=commAmount,
                                  Remark="Commission Credit - " + refTxnId,
                                  AddedById=addedById }, txn);

                        // User.UserBal is set by tr_TxnLedger_Compute_OPBal


                        txn.Commit();
                    }
                    catch
                    {
                        txn.Rollback();
                        throw;
                    }
                }
            }
        }

        public void LogRequestResponse(int userId, int urlId, long recId,
            string userTxnId, string customerNo, string requestTxt, string responseTxt)
        {
            using (var c = new SqlConnection(_conn))
                c.Execute(@"
                    INSERT INTO RequestResponse
                        (UserId, UrlId, RecId, RefId, RequestTxt, ResponseText, AddedDate, UserTxnId, CustomerNo)
                    VALUES
                        (@UserId, @UrlId, @RecId, @RefId, @RequestTxt, @ResponseText, GETDATE(), @UserTxnId, @CustomerNo)",
                    new { UserId=userId, UrlId=urlId, RecId=recId, RefId=userTxnId,
                          RequestTxt=requestTxt, ResponseText=responseTxt,
                          UserTxnId=userTxnId, CustomerNo=customerNo });
        }

        public List<RechargeHistoryItem> GetRecentRecharges(int userId, int count = 10)
        {
            const string sql = @"
                SELECT TOP (@Count)
                    ROW_NUMBER() OVER (ORDER BY r.RequestTime DESC) AS SrNo,
                    r.UserTxnId  AS TxnId,
                    r.CustomerNo AS Number,
                    ISNULL(o.Name, '-') AS Operator,
                    r.Amount,
                    ISNULL(r.Recharge_Commision, 0) AS Commission,
                    CASE r.StatusId WHEN 1 THEN 'Success' WHEN 2 THEN 'Failed' WHEN 3 THEN 'Pending' ELSE 'Hold' END AS Status,
                    r.RequestTime AS Date
                FROM Recharge r
                LEFT JOIN [Operator] o ON o.Id = r.OpId
                WHERE r.UserId = @UserId
                ORDER BY r.RequestTime DESC";

            using (var c = new SqlConnection(_conn))
                return c.Query<RechargeHistoryItem>(sql, new { UserId=userId, Count=count }).ToList();
        }

        // ── Recharge2 / full-routing methods ────────────────────────────────

        public Operator GetOperatorByCode(string opCode)
        {
            using (var c = new SqlConnection(_conn))
                return c.QueryFirstOrDefault<Operator>(
                    @"SELECT Id, Name, OpCode AS OperatorCode,
                             API1_Id, SwitchTypeId, IsActive
                      FROM [Operator]
                      WHERE OpCode = @OpCode AND IsActive = 1",
                    new { OpCode = opCode });
        }

        public Circle GetCircleByCode(string circleCode)
        {
            using (var c = new SqlConnection(_conn))
                return c.QueryFirstOrDefault<Circle>(
                    "SELECT Id, CircleName, CircleCode FROM Circle WHERE CircleCode = @Code",
                    new { Code = circleCode });
        }

        public ApiUrlInfo GetApiUrlByApiId(int apiId)
        {
            const string sql = @"
                SELECT TOP 1
                    a.Id        AS ApiId,
                    a.ApiUserId, a.ApiPassword, a.Remark,
                    u.Id        AS UrlId,
                    u.URL       AS Url,
                    ISNULL(u.Method,'GET') AS Method,
                    u.PostData,
                    u.ResType
                FROM ApiSource a
                INNER JOIN ApiUrl    u ON u.ApiId = a.Id
                INNER JOIN ApiUrlType t ON t.Id = u.UrlTypeId AND t.TypeName = 'RechargeRequest'
                WHERE a.Id = @ApiId AND a.IsActive = 1";

            using (var c = new SqlConnection(_conn))
                return c.QueryFirstOrDefault<ApiUrlInfo>(sql, new { ApiId = apiId });
        }

        public RechargeValidationResult ValidateRechargeRequest(
            int userId, string mobileNo, decimal amount,
            int opId, int circleId, string refTxnId, string ipAddress = null)
        {
            var p = new DynamicParameters();
            // ── Input params (match SP signature exactly) ────────────────────
            p.Add("@UserId",    userId,               DbType.Int32);
            p.Add("@MobileNo",  mobileNo,             DbType.String);
            p.Add("@Amount",    amount,               DbType.Decimal, precision: 18, scale: 4);
            p.Add("@OpId",      opId,                 DbType.Int32);
            p.Add("@CircleId",  circleId,             DbType.Int32);
            p.Add("@RefTxnId",  refTxnId,             DbType.String);
            p.Add("@IPAddress", ipAddress ?? string.Empty, DbType.String);

            // ── Output params – use nullable types to survive DBNull ─────────
            // @ErrorCode: 0 = success; non-zero = specific error code
            p.Add("@ErrorCode",        null, DbType.Int32,   ParameterDirection.Output);
            p.Add("@ErrorDesc",        null, DbType.String,  ParameterDirection.Output, 250);
            p.Add("@Log",              null, DbType.String,  ParameterDirection.Output, 250);
            p.Add("@SwitchTypeId",     null, DbType.Int32,   ParameterDirection.Output);
            p.Add("@Api1",             null, DbType.Int32,   ParameterDirection.Output);
            p.Add("@Api2",             null, DbType.Int32,   ParameterDirection.Output);
            p.Add("@Api3",             null, DbType.Int32,   ParameterDirection.Output);
            p.Add("@OpTypeId",         null, DbType.Int32,   ParameterDirection.Output);
            p.Add("@SerialCircleId",   null, DbType.Int32,   ParameterDirection.Output);
            p.Add("@SerialCircleCode", null, DbType.String,  ParameterDirection.Output, 10);
            p.Add("@DebitAmount",      null, DbType.Decimal, ParameterDirection.Output, precision: 18, scale: 4);
            p.Add("@CommAmount",       null, DbType.Decimal, ParameterDirection.Output, precision: 18, scale: 4);

            using (var c = new SqlConnection(_conn))
                c.Execute("SP_RechargeRequestValidation", p,
                    commandType: CommandType.StoredProcedure);

            // Read all outputs safely with null coalescing
            return new RechargeValidationResult
            {
                StatusCode       = p.Get<int?>   ("@ErrorCode")        ?? 1,
                StatusMsg        = p.Get<string> ("@ErrorDesc")        ?? string.Empty,
                Log              = p.Get<string> ("@Log")              ?? string.Empty,
                SwitchTypeId     = p.Get<int?>   ("@SwitchTypeId")     ?? RouteType.COMMON_ROUTE,
                Api1             = p.Get<int?>   ("@Api1")             ?? 0,
                Api2             = p.Get<int?>   ("@Api2")             ?? 0,
                Api3             = p.Get<int?>   ("@Api3")             ?? 0,
                OpTypeId         = p.Get<int?>   ("@OpTypeId")         ?? 0,
                SerialCircleId   = p.Get<int?>   ("@SerialCircleId")   ?? 0,
                SerialCircleCode = p.Get<string> ("@SerialCircleCode") ?? string.Empty,
                DebitAmount      = p.Get<decimal?>("@DebitAmount")     ?? 0m,
                CommAmount       = p.Get<decimal?>("@CommAmount")      ?? 0m
            };
        }

        // ── Shared routing SQL ───────────────────────────────────────────────

        private const string _routeSelectSql = @"
            SELECT cr.ApiId,
                   cr.Priority       AS PriorityId,
                   cr.CircleFilter,
                   cr.BlockUser,
                   cr.UserFilter,
                   ISNULL(cr.MinRO, 0) AS MinRO,
                   cr.Id             AS RouteId,
                   cr.FTypeId,
                   cr.RouteOP1,
                   cr.Priority       AS RoutePriorityId,
                   cr.AmountFilter
            FROM CommanRouting cr
            WHERE cr.OpId = @OpId AND cr.IsActive = 1
            ORDER BY cr.Priority";

        public List<ApiPriorityDto> GetCommanRouting(int opId, decimal amount, string circleCode)
        {
            using (var c = new SqlConnection(_conn))
            {
                var rows = c.Query<ApiPriorityDto>(_routeSelectSql, new { OpId = opId }).ToList();
                return rows.Where(r =>
                    CircleMatchesFilter(circleCode, r.CircleFilter) &&
                    AmountMatchesFilter(amount, r.AmountFilter, r.FTypeId ?? 1)
                ).ToList();
            }
        }

        /// <summary>Circle wise: CircleRouting API1→3 for this operator + circle; if none set, Common Routing for the circle.</summary>
        public List<ApiPriorityDto> GetCircleRouting(int opId, int circleId, decimal amount)
        {
            using (var c = new SqlConnection(_conn))
            {
                var fixedRoutes = ApiSlots(c.QueryFirstOrDefault(
                    "SELECT API1_Id, API2_Id, API3_Id FROM CircleRouting WHERE OpId = @OpId AND CircleId = @CircleId",
                    new { OpId = opId, CircleId = circleId }));
                if (fixedRoutes.Count > 0) return fixedRoutes;

                string circleCode = c.ExecuteScalar<string>(
                    "SELECT ISNULL(CircleCode,'') FROM Circle WHERE Id = @Id",
                    new { Id = circleId }) ?? string.Empty;

                var rows = c.Query<ApiPriorityDto>(_routeSelectSql, new { OpId = opId }).ToList();
                return rows.Where(r =>
                    CircleMatchesFilter(circleCode, r.CircleFilter) &&
                    AmountMatchesFilter(amount, r.AmountFilter, r.FTypeId ?? 1)
                ).ToList();
            }
        }

        public List<ApiPriorityDto> GetAmountRoutes(int opId, int circleId, decimal amount)
        {
            using (var c = new SqlConnection(_conn))
            {
                var rows = c.Query<ApiPriorityDto>(_routeSelectSql, new { OpId = opId }).ToList();
                return rows.Where(r =>
                    AmountMatchesFilter(amount, r.AmountFilter, r.FTypeId ?? 1)
                ).ToList();
            }
        }

        /// <summary>Operator wise: Operator.API1→3 (Switch > Operator Switch); if none set, Common Routing.</summary>
        public List<ApiPriorityDto> GetOperatorRoutes(int opId, decimal amount)
        {
            using (var c = new SqlConnection(_conn))
            {
                var fixedRoutes = ApiSlots(c.QueryFirstOrDefault(
                    "SELECT API1_Id, API2_Id, API3_Id FROM [Operator] WHERE Id = @OpId", new { OpId = opId }));
                if (fixedRoutes.Count > 0) return fixedRoutes;

                var rows = c.Query<ApiPriorityDto>(_routeSelectSql, new { OpId = opId }).ToList();
                return rows.Where(r =>
                    AmountMatchesFilter(amount, r.AmountFilter, r.FTypeId ?? 1)
                ).ToList();
            }
        }

        /// <summary>API1_Id..API3_Id of an Operator / CircleRouting row → routes in that order (no filters).</summary>
        private static List<ApiPriorityDto> ApiSlots(dynamic row)
        {
            var list = new List<ApiPriorityDto>();
            if (row == null) return list;

            int?[] ids = { (int?)row.API1_Id, (int?)row.API2_Id, (int?)row.API3_Id };
            int priority = 1;
            foreach (var id in ids)
            {
                if ((id ?? 0) <= 0 || list.Any(r => r.ApiId == id.Value)) continue;
                list.Add(new ApiPriorityDto
                {
                    ApiId = id.Value, PriorityId = priority, RoutePriorityId = priority,
                    CircleFilter = "All", UserFilter = "All", FTypeId = 1
                });
                priority++;
            }
            return list;
        }

        public CreateRechargeResult CreateRecharge(
            int    userId,
            string customerNo,
            decimal amount,
            decimal debitAmount,
            int    opId,
            int    circleId,
            int    apiId,
            string userTxnId,
            string ourRef,
            string ipAddress     = null,
            int    switchTypeId  = 0,
            long   switchedRecId = 0,
            int    mediumId      = 2,
            string circleFilter  = null)
        {
            var p = new DynamicParameters();

            // ── Input parameters (match usp_RechargeCreate exactly) ──────────
            p.Add("@ApiId",         apiId,                          DbType.Int32);
            p.Add("@UserId",        userId,                         DbType.Int32);
            p.Add("@IPAddress",     ipAddress ?? string.Empty,      DbType.String);
            p.Add("@CustomerNo",    customerNo,                     DbType.String);
            p.Add("@Amount",        amount,                         DbType.Decimal, precision: 18, scale: 4);
            p.Add("@OpId",          opId,                           DbType.Int32);
            p.Add("@CircleId",      circleId,                       DbType.Int32);
            p.Add("@UserTxnId",     userTxnId,                      DbType.String);
            p.Add("@OurRef",        ourRef ?? userTxnId,            DbType.String);
            p.Add("@DebitAmount",   debitAmount,                    DbType.Decimal, precision: 18, scale: 4);
            p.Add("@IsSwitch",      switchedRecId > 0 ? 1 : 0,     DbType.Boolean);
            p.Add("@SwitchedRecId", switchedRecId,                  DbType.Int64);
            p.Add("@MediumId",      mediumId,                       DbType.Int32);
            p.Add("@SwitchTypeId",  switchTypeId,                   DbType.Int32);
            p.Add("@CircleFilter",  circleFilter,                   DbType.String);

            // ── Output parameters — all nullable to survive DBNull ────────────
            // Decimal outputs need precision/scale: without them SqlClient uses scale 0 and drops the paise.
            p.Add("@ApiUrl",         null, DbType.String,  ParameterDirection.Output, 500);
            p.Add("@Method",         null, DbType.String,  ParameterDirection.Output, 50);
            p.Add("@ContentType",    null, DbType.String,  ParameterDirection.Output, 100);
            p.Add("@ResType",        null, DbType.String,  ParameterDirection.Output, 100);
            p.Add("@PostData",       null, DbType.String,  ParameterDirection.Output, 500);
            p.Add("@UrlId",          null, DbType.Int32,   ParameterDirection.Output);
            p.Add("@ApiUserId",      null, DbType.String,  ParameterDirection.Output, 50);
            p.Add("@ApiPassword",    null, DbType.String,  ParameterDirection.Output, 100);
            p.Add("@ApiOptional",    null, DbType.String,  ParameterDirection.Output, 100);
            p.Add("@OpCode",         null, DbType.String,  ParameterDirection.Output, 50);
            p.Add("@ExtraUrl",       null, DbType.String,  ParameterDirection.Output, 500);
            p.Add("@ExtraUrlData",   null, DbType.String,  ParameterDirection.Output, 500);
            p.Add("@RecId",          null, DbType.Int64,   ParameterDirection.Output);
            p.Add("@TxnId",          null, DbType.Int64,   ParameterDirection.Output);
            p.Add("@ErrorCode",      null, DbType.Int32,   ParameterDirection.Output);
            p.Add("@ErrorDesc",      null, DbType.String,  ParameterDirection.Output, 50);
            p.Add("@Log",            null, DbType.String,  ParameterDirection.Output, 250);
            p.Add("@ApiTypeId",      null, DbType.Int32,   ParameterDirection.Output);
            p.Add("@ApiBal",         null, DbType.Decimal, ParameterDirection.Output, precision: 18, scale: 4);
            p.Add("@LapuBal",        null, DbType.Decimal, ParameterDirection.Output, precision: 18, scale: 4);
            p.Add("@Comm1",          null, DbType.Decimal, ParameterDirection.Output, precision: 18, scale: 4);
            p.Add("@CircleCode",     null, DbType.String,  ParameterDirection.Output, 100);
            p.Add("@CircleExtraUrl", null, DbType.String,  ParameterDirection.Output, 100);
            p.Add("@CircleExtraData",null, DbType.String,  ParameterDirection.Output, 100);

            using (var c = new SqlConnection(_conn))
                c.Execute("usp_RechargeCreate", p, commandType: CommandType.StoredProcedure);

            return new CreateRechargeResult
            {
                RecId           = p.Get<long?>   ("@RecId")           ?? 0L,
                TxnId           = p.Get<long?>   ("@TxnId")           ?? 0L,
                ApiUrl          = p.Get<string>  ("@ApiUrl")          ?? string.Empty,
                Method          = p.Get<string>  ("@Method")          ?? "GET",
                ContentType     = p.Get<string>  ("@ContentType")     ?? string.Empty,
                ResType         = p.Get<string>  ("@ResType")         ?? string.Empty,
                PostData        = p.Get<string>  ("@PostData")        ?? string.Empty,
                UrlId           = p.Get<int?>    ("@UrlId")           ?? 0,
                ApiUserId       = p.Get<string>  ("@ApiUserId")       ?? string.Empty,
                ApiPassword     = p.Get<string>  ("@ApiPassword")     ?? string.Empty,
                ApiOptional     = p.Get<string>  ("@ApiOptional")     ?? string.Empty,
                OpCode          = p.Get<string>  ("@OpCode")          ?? string.Empty,
                ExtraUrl        = p.Get<string>  ("@ExtraUrl")        ?? string.Empty,
                ExtraUrlData    = p.Get<string>  ("@ExtraUrlData")    ?? string.Empty,
                CircleCode      = p.Get<string>  ("@CircleCode")      ?? string.Empty,
                CircleExtraUrl  = p.Get<string>  ("@CircleExtraUrl")  ?? string.Empty,
                CircleExtraData = p.Get<string>  ("@CircleExtraData") ?? string.Empty,
                ApiTypeId       = p.Get<int?>    ("@ApiTypeId")       ?? 0,
                ApiBal          = p.Get<decimal?>("@ApiBal")          ?? 0m,
                LapuBal         = p.Get<decimal?>("@LapuBal")         ?? 0m,
                Comm1           = p.Get<decimal?>("@Comm1")           ?? 0m,
                StatusCode      = p.Get<int?>    ("@ErrorCode")       ?? 1,
                StatusMsg       = p.Get<string>  ("@ErrorDesc")       ?? string.Empty,
                Log             = p.Get<string>  ("@Log")             ?? string.Empty
            };
        }

        public void AddUpdateReqRes(long recId, string reqTxt, string respTxt, int urlId)
        {
            int? urlIdValue = urlId > 0 ? urlId : (int?)null;

            using (var c = new SqlConnection(_conn))
            {
                // Pull userId / txnId from the Recharge row so we can INSERT if needed
                var info = c.QueryFirstOrDefault(
                    "SELECT UserId, UserTxnId, CustomerNo FROM Recharge WHERE Id = @Id",
                    new { Id = recId });

                int    userId    = info != null ? (int)info.UserId        : 0;
                string userTxnId = info != null ? (string)info.UserTxnId ?? "" : "";
                string custNo    = info != null ? (string)info.CustomerNo ?? "" : "";

                int exists = c.ExecuteScalar<int>(
                    "SELECT COUNT(1) FROM RequestResponse WHERE RecId = @RecId",
                    new { RecId = recId });

                if (exists > 0)
                {
                    c.Execute(@"
                        UPDATE RequestResponse
                        SET UrlId = @UrlId, RequestTxt = @Req, ResponseText = @Resp, AddedDate = GETDATE()
                        WHERE RecId = @RecId",
                        new { RecId=recId, UrlId=urlIdValue, Req=reqTxt, Resp=respTxt });
                }
                else
                {
                    c.Execute(@"
                        INSERT INTO RequestResponse
                            (UserId, UrlId, RecId, RefId, RequestTxt, ResponseText,
                             AddedDate, UserTxnId, CustomerNo)
                        VALUES
                            (@UserId, @UrlId, @RecId, @RefId, @Req, @Resp,
                             GETDATE(), @TxnId, @CustNo)",
                        new { UserId=userId, UrlId=urlIdValue, RecId=recId, RefId=userTxnId,
                              Req=reqTxt, Resp=respTxt, TxnId=userTxnId, CustNo=custNo });
                }
            }
        }

        public List<FilterTag> GetFilterTags(int apiId)
        {
            using (var c = new SqlConnection(_conn))
                return c.Query<FilterTag>(
                    @"SELECT Id, ApiId, TagName, TagValue, StatusId
                      FROM FilterRespTag
                      WHERE ApiId = @ApiId AND IsActive = 1
                      ORDER BY Id",
                    new { ApiId = apiId }).ToList();
        }

        public List<TagValueRow> GetTagValues(int apiId, int urlId)
        {
            using (var c = new SqlConnection(_conn))
                return c.Query<TagValueRow>(
                    @"SELECT v.Id, ISNULL(v.TagId, 0) AS TagId, g.Name AS TagName, v.CompareTxt,
                             v.PreTxt, v.PostText, v.PreMargin, v.PostMargin, v.TagMsg, v.ResSeparator, v.TagIndex
                      FROM TagValue v
                      LEFT JOIN Tag g ON g.Id = v.TagId
                      WHERE v.ApiId = @ApiId AND v.UrlId = @UrlId
                      ORDER BY v.Id",
                    new { ApiId = apiId, UrlId = urlId }).ToList();
        }

        public RechargeReceipt GetRechargeReceipt(long recId, int? userId)
        {
            using (var c = new SqlConnection(_conn))
                return c.QueryFirstOrDefault<RechargeReceipt>(@"
                    SELECT r.Id AS RecId, r.UserId, r.UserTxnId, r.OurRefTxnId, r.ApiTxnId, r.OptTxnId,
                           r.CustomerNo, ISNULL(o.Name, '-') AS Operator, t.TypeName AS OperatorType,
                           ci.CircleName AS Circle, r.Amount,
                           ISNULL(r.Recharge_Commision, 0) AS Commission,
                           ISNULL(r.StatusId, 3) AS StatusId, r.RequestTime, r.ResponseTime,
                           r.UserBal AS BalanceAfter
                    FROM Recharge r
                    LEFT JOIN [Operator]   o  ON o.Id  = r.OpId
                    LEFT JOIN OperatorType t  ON t.Id  = o.OpTypeId
                    LEFT JOIN Circle       ci ON ci.Id = r.CircleId
                    WHERE r.Id = @RecId AND (@UserId IS NULL OR r.UserId = @UserId)",
                    new { RecId = recId, UserId = userId });
        }

        public int? GetRechargeStatusId(long recId)
        {
            using (var c = new SqlConnection(_conn))
                return c.ExecuteScalar<int?>(
                    "SELECT StatusId FROM Recharge WHERE Id = @Id", new { Id = recId });
        }

        public void UpdateRechargeStatus(long recId, int userId, int statusId,
            string apiTxnId, string optTxnId, string statusMsg, string remark,
            out bool isDownline, out bool isRefund, out string spLog,
            int opId = 0, decimal apiBal = 0, string updateType = "StatusWithCheck")
        {
            var p = new DynamicParameters();
            p.Add("@UpdateType", updateType);
            p.Add("@RecId",      recId);
            p.Add("@StatusId",   statusId);
            p.Add("@Remark",     string.IsNullOrEmpty(remark) ? "StatusWithCheck" : remark);

            // Optional params are only sent when set, so the SP keeps its own defaults
            if (userId > 0)                            p.Add("@UserId",    userId);
            if (!string.IsNullOrWhiteSpace(apiTxnId))  p.Add("@ApiTxnId",  apiTxnId);
            if (!string.IsNullOrWhiteSpace(optTxnId))  p.Add("@OptTxnId",  optTxnId);
            if (!string.IsNullOrWhiteSpace(statusMsg)) p.Add("@StatusMsg", statusMsg);
            if (opId > 0)                              p.Add("@OpId",      opId);
            if (apiBal > 0)                            p.Add("@ApiBal",    apiBal);

            p.Add("@Log",        null, DbType.String,  ParameterDirection.Output, 250);
            p.Add("@IsRefund",   null, DbType.Boolean, ParameterDirection.Output);
            p.Add("@IsDownline", null, DbType.Boolean, ParameterDirection.Output);

            using (var c = new SqlConnection(_conn))
                c.Execute("usp_UpdateRechargeStatus", p, commandType: CommandType.StoredProcedure);

            isRefund   = p.Get<bool?>("@IsRefund")   ?? false;
            isDownline = p.Get<bool?>("@IsDownline") ?? false;
            spLog      = p.Get<string>("@Log")       ?? string.Empty;
        }

        // ── Vendor callback ──────────────────────────────────────────────────

        public CallbackApiInfo GetCallbackApi(string callbackId)
        {
            if (string.IsNullOrWhiteSpace(callbackId)) return null;

            using (var c = new SqlConnection(_conn))
                return c.QueryFirstOrDefault<CallbackApiInfo>(@"
                    SELECT TOP 1 s.Id AS ApiId, s.ApiName, s.CallbackIPs, u.Id AS UrlId, u.ResType
                    FROM ApiSource s
                    LEFT JOIN ApiUrl u ON u.ApiId = s.Id AND u.UrlTypeId = 4
                    WHERE s.CallbackId = @CallbackId",
                    new { CallbackId = callbackId.Trim() });
        }

        public CallbackRecharge FindCallbackRecharge(int apiId, string ourRef, string apiTxnId)
        {
            bool hasRef = !string.IsNullOrWhiteSpace(ourRef);
            bool hasApi = !string.IsNullOrWhiteSpace(apiTxnId);
            if (!hasRef && !hasApi) return null;

            // Only recharges routed to this vendor; our own ref beats the vendor's txn id,
            // newest first since UserTxnId is only unique per user.
            using (var c = new SqlConnection(_conn))
                return c.QueryFirstOrDefault<CallbackRecharge>(@"
                    SELECT TOP 1
                        r.Id AS RecId, r.UserId, r.ApiId, r.OpId, r.StatusId, r.Amount,
                        r.CustomerNo, r.UserTxnId, r.OurRefTxnId, r.ApiTxnId, r.OptTxnId,
                        o.Name AS OperatorName, o.OpCode AS OperatorCode, ci.CircleCode,
                        u.CallbackURL AS UserCallbackUrl
                    FROM Recharge r
                    LEFT JOIN [Operator] o  ON o.Id  = r.OpId
                    LEFT JOIN Circle     ci ON ci.Id = r.CircleId
                    LEFT JOIN [User]     u  ON u.Id  = r.UserId
                    WHERE r.ApiId = @ApiId
                      AND (   (@Ref    IS NOT NULL AND (r.OurRefTxnId = @Ref OR r.UserTxnId = @Ref))
                           OR (@ApiTxn IS NOT NULL AND r.ApiTxnId = @ApiTxn))
                    ORDER BY CASE WHEN r.OurRefTxnId = @Ref THEN 0
                                  WHEN r.UserTxnId   = @Ref THEN 1 ELSE 2 END,
                             r.RequestTime DESC",
                    new
                    {
                        ApiId  = apiId,
                        Ref    = hasRef ? ourRef.Trim()   : null,
                        ApiTxn = hasApi ? apiTxnId.Trim() : null
                    });
        }

        public StatusCheckTarget GetStatusCheckTarget(long recId)
        {
            using (var c = new SqlConnection(_conn))
                return c.QueryFirstOrDefault<StatusCheckTarget>(@"
                    SELECT TOP 1
                        r.Id AS RecId, r.UserId, ISNULL(r.ApiId, 0) AS ApiId, r.OpId, r.StatusId, r.Amount,
                        r.CustomerNo, r.UserTxnId, r.OurRefTxnId, r.ApiTxnId, r.OptTxnId,
                        o.Name AS OperatorName, o.OpCode AS OperatorCode, ci.CircleCode,
                        us.CallbackURL AS UserCallbackUrl,
                        a.ApiName, a.ApiUserId, a.ApiPassword, a.Remark AS ApiKey,
                        ISNULL(u.Id, 0) AS UrlId, u.URL AS Url, ISNULL(u.Method, 'GET') AS Method,
                        u.PostData, u.ResType, ISNULL(u.IsActive, 0) AS UrlActive
                    FROM Recharge r
                    LEFT JOIN [Operator] o  ON o.Id  = r.OpId
                    LEFT JOIN Circle     ci ON ci.Id = r.CircleId
                    LEFT JOIN [User]     us ON us.Id = r.UserId
                    LEFT JOIN ApiSource  a  ON a.Id  = r.ApiId
                    LEFT JOIN ApiUrl     u  ON u.ApiId = r.ApiId
                                           AND u.UrlTypeId = (SELECT TOP 1 Id FROM ApiUrlType WHERE TypeName = 'StatusCheck')
                    WHERE r.Id = @RecId",
                    new { RecId = recId });
        }

        public void InsertReqRes(int userId, int urlId, long recId, string refId, string remark,
            string reqTxt, string respTxt, string customerNo, string userTxnId)
        {
            using (var c = new SqlConnection(_conn))
                c.Execute(@"
                    INSERT INTO RequestResponse
                        (UserId, UrlId, RecId, RefId, Remark, RequestTxt, ResponseText,
                         AddedDate, CustomerNo, UserTxnId)
                    VALUES
                        (@UserId, @UrlId, @RecId, @RefId, @Remark, @Req, @Resp,
                         GETDATE(), @CustomerNo, @UserTxnId)",
                    new
                    {
                        // FKs to User / ApiUrl / Recharge → NULL when unknown
                        UserId = userId > 0 ? userId : (int?)null,
                        UrlId  = urlId  > 0 ? urlId  : (int?)null,
                        RecId  = recId  > 0 ? recId  : (long?)null,
                        RefId  = Cut(refId, 50), Remark = Cut(remark, 100),
                        Req = reqTxt, Resp = respTxt,
                        CustomerNo = Cut(customerNo, 50), UserTxnId = Cut(userTxnId, 50)
                    });
        }

        // ── Private helpers ──────────────────────────────────────────────────

        private static string Cut(string s, int max)
            => string.IsNullOrEmpty(s) ? s : (s.Length <= max ? s : s.Substring(0, max));

        private static bool CircleMatchesFilter(string circleCode, string filter)
        {
            if (string.IsNullOrWhiteSpace(filter) ||
                filter.Equals("All", StringComparison.OrdinalIgnoreCase))
                return true;
            if (string.IsNullOrWhiteSpace(circleCode))
                return true;
            return filter.Split(',').Any(part =>
                part.Trim().Equals(circleCode.Trim(), StringComparison.OrdinalIgnoreCase));
        }

        private static bool AmountMatchesFilter(decimal amount, string filter, int fTypeId)
        {
            if (string.IsNullOrWhiteSpace(filter)) return true;

            if (fTypeId == 2) // Exact amount list
            {
                return filter.Split(',').Any(part =>
                    decimal.TryParse(part.Trim(), NumberStyles.Number,
                        CultureInfo.InvariantCulture, out decimal v) && v == amount);
            }

            // Range  (e.g. "10-5000")
            int dash = filter.IndexOf('-');
            if (dash > 0 &&
                decimal.TryParse(filter.Substring(0, dash).Trim(),
                    NumberStyles.Number, CultureInfo.InvariantCulture, out decimal min) &&
                decimal.TryParse(filter.Substring(dash + 1).Trim(),
                    NumberStyles.Number, CultureInfo.InvariantCulture, out decimal max))
            {
                return amount >= min && amount <= max;
            }

            return true; // unparseable filter -> allow
        }
    }
}
