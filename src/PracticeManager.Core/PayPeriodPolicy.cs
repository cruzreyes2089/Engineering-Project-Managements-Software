namespace PracticeManager.Core;
public sealed record PayPeriodPolicy(string Mode,DateOnly Anchor)
{
 public void Validate(){if(Mode is not ("Weekly" or "Biweekly" or "Semimonthly" or "Monthly")||Anchor.Year<1900||Anchor.Year>9998)throw new ArgumentException("Select a pay period and valid reference date.");}
 public (DateOnly Start,DateOnly End) PeriodContaining(DateOnly date)
 {
  Validate();if(date.Year<1900||date.Year>9998)throw new ArgumentException("Date outside supported report range.");
  if(Mode is "Weekly" or "Biweekly"){int length=Mode=="Weekly"?7:14;int delta=date.DayNumber-Anchor.DayNumber;int offset=((delta%length)+length)%length;var start=date.AddDays(-offset);return(start,start.AddDays(length-1));}
  int last=DateTime.DaysInMonth(date.Year,date.Month);return Mode=="Monthly"?(new(date.Year,date.Month,1),new(date.Year,date.Month,last)):date.Day<=15?(new(date.Year,date.Month,1),new(date.Year,date.Month,15)):(new(date.Year,date.Month,16),new(date.Year,date.Month,last));
 }
}
