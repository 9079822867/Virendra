using System;
using System.Collections.Generic;
using System.Linq;

namespace VIRENDRA.Models
{
    // Matches real DB table: TxnLedger
    public class TxnLedger
    {
        public long    Id        { get; set; }
        public long?   RecId     { get; set; }
        public int     UserId    { get; set; }
        public string  RefTxnId  { get; set; }
        public DateTime? TxnDate { get; set; }
        public decimal OP_Bal    { get; set; }
        public decimal CR_Amt    { get; set; }
        public decimal DB_Amt    { get; set; }
        public decimal CL_Bal    { get; set; }   // persisted computed: OP_Bal + CR_Amt - DB_Amt
        public int?    TxnTypeId { get; set; }
        public int?    AmtTypeId { get; set; }
        public string  Remark    { get; set; }
        public int?    AddedById { get; set; }
    }

    /// <summary>One transaction in the transaction-wise ledger (user TxnLedger or vendor ApiWalletTxn).</summary>
    public class TxnWiseLedgerRow
    {
        public long      Id             { get; set; }   // first ledger entry of the transaction
        public DateTime  Date           { get; set; }
        public long?     RecId          { get; set; }
        public string    RefTxnId       { get; set; }
        public int       Entries        { get; set; }   // ledger entries rolled into this row
        public string    PartyName      { get; set; }   // user or vendor
        public string    Number         { get; set; }
        public string    Operator       { get; set; }
        public decimal?  RechargeAmount { get; set; }
        public string    Status         { get; set; }
        public decimal   Opening        { get; set; }
        public decimal   Debit          { get; set; }
        public decimal   Commission     { get; set; }
        public decimal   Credit         { get; set; }   // top-up, refund and other credits
        public decimal   Closing        { get; set; }
        public string    Remark         { get; set; }
    }

    public class TxnWiseLedgerViewModel
    {
        public string   Mode       { get; set; }   // "user" or "vendor"
        public DateTime FromDate   { get; set; }
        public DateTime ToDate     { get; set; }
        public int?     PartyId    { get; set; }   // vendor filter (vendor mode)
        public string   SearchText { get; set; }
        public bool     ShowParty  { get; set; }   // admins see whose row it is
        public List<LookupItem> Vendors { get; set; } = new List<LookupItem>();
        public List<TxnWiseLedgerRow> Items { get; set; } = new List<TxnWiseLedgerRow>();

        public decimal TotalDebit      => Items.Sum(i => i.Debit);
        public decimal TotalCommission => Items.Sum(i => i.Commission);
        public decimal TotalCredit     => Items.Sum(i => i.Credit);
    }
}
