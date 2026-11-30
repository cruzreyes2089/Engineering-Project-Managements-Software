namespace PracticeManager.Core;
public sealed record AttendanceSession(long Id,DateTimeOffset ClockIn,DateTimeOffset? ClockOut,long? CorrectionId=null,string EntrySource="Clock",string State="Closed");
public sealed record WorkSubmissionInput(Guid OperationKey,long TaskId,DateOnly Date,string Kind,int? Minutes,decimal? Amount,string? Category,string Description);
public sealed record OwnWorkSubmission(long Id,string ProjectNumber,string Task,string Kind,DateOnly Date,int? Minutes,decimal? Amount,string? Category,string Description,string ReviewState,long TaskId=0,long? ReplacesId=null,long? ReplacementId=null,long? ClosureId=null,string? HistoricalReason=null,long? CurrentClosureId=null,long ProjectId=0)
{
 public decimal? Hours=>Minutes.HasValue?Minutes.Value/60m:null;
 public long? DirectAccessId{get;init;}
 public decimal? MileageMiles{get;init;}
 public bool IsDirectActivity=>DirectAccessId.HasValue;
 public string? ExpenseDisplayCategory=>Kind=="Expense"&&IsDirectActivity&&string.Equals(Task,"Mileage",StringComparison.OrdinalIgnoreCase)?"Mileage":Category;
 public decimal? ExpenseDisplayAmount=>ExpenseDisplayCategory=="Mileage"?null:Amount;
}
public sealed record WorkReviewRow(long Id,string Employee,string ProjectNumber,string Task,string Kind,DateOnly Date,int? Minutes,decimal? Amount,string? Category,string Description,string ReviewState,long TaskId=0,long? ReplacesId=null,long? ReplacementId=null,long? ClosureId=null,string? HistoricalReason=null,long? CurrentClosureId=null,long ProjectId=0)
{
 public decimal? Hours=>Minutes.HasValue?Minutes.Value/60m:null;
 public decimal? MileageMiles{get;init;}
 // Transient UI selection; authoritative classification is written only by the service.
 public bool? ClientBillable{get;set;}
 public bool CanSelectBilling{get;set;}
 // Keep WPF selection hash stable when transient checkbox state changes.
 public override int GetHashCode()=>Id.GetHashCode();
}
public sealed record WorkBillingRow(long Id,string Employee,string ProjectNumber,string Task,string Kind,DateOnly Date,int? Minutes,decimal? Amount,string? Category,string Description,string Classification)
{
 public decimal? Hours=>Minutes.HasValue?Minutes.Value/60m:null;
 public decimal? MileageMiles{get;init;}
}
