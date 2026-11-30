using System.Globalization;
using Microsoft.Data.Sqlite;
using PracticeManager.Core;
namespace PracticeManager.Persistence;
public enum SignInResult { Denied, Authenticated, PasswordChangeRequired }
public sealed partial class LocalPractice
{
 private long RequireAdministration(SqliteConnection c,SqliteTransaction t)
 {
  var actor=Require(c,t,"Administration.Manage");
  if(Convert.ToInt64(Scalar(c,t,"SELECT count(*) FROM users u JOIN roles r ON r.id=u.role_id WHERE u.id=$i AND r.name='Administrator'",("$i",actor)))!=1)throw new UnauthorizedAccessException("Administrator role required.");
  return actor;
 }
 public (string Name,string ClientPrefix) ReadCompanySettings()
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:true);RequireAdministration(c,t);
  using var q=Command(c,t,"SELECT name,client_prefix FROM firms WHERE id=1");using var r=q.ExecuteReader();
  if(!r.Read())throw new InvalidOperationException("Company settings unavailable.");
  return(r.GetString(0),r.GetString(1));
 }
 public IReadOnlyList<StaffRole> ReadStaffRoles()
 {
  using var c=Open();using var t=c.BeginTransaction();RequireAdministration(c,t);using var q=Command(c,t,"SELECT id,name FROM roles ORDER BY name");using var r=q.ExecuteReader();var rows=new List<StaffRole>();while(r.Read())rows.Add(new(r.GetInt64(0),r.GetString(1)));return rows.AsReadOnly();
 }
 public IReadOnlyList<StaffAccount> ReadStaffAccounts()
 {
  using var c=Open();using var t=c.BeginTransaction();RequireAdministration(c,t);using var q=Command(c,t,"SELECT u.id,u.username,r.name,u.active,u.force_password_change,u.credential_revision FROM users u JOIN roles r ON r.id=u.role_id ORDER BY u.username");using var r=q.ExecuteReader();var rows=new List<StaffAccount>();while(r.Read())rows.Add(new(r.GetInt64(0),r.GetString(1),r.GetString(2),r.GetInt64(3)==1,r.GetInt64(4)==1,r.GetInt64(5)));return rows.AsReadOnly();
 }
 public IReadOnlyList<StaffGrant> ReadStaffGrants(long role)
 {
  using var c=Open();using var t=c.BeginTransaction();RequireAdministration(c,t);
  if(Scalar(c,t,"SELECT name FROM roles WHERE id=$r",("$r",role)) is not string name)throw new ArgumentException("Role unavailable.");
  using var q=Command(c,t,"SELECT p.code,coalesce(rp.allowed,0) FROM permissions p LEFT JOIN role_permissions rp ON rp.permission_code=p.code AND rp.role_id=$r ORDER BY p.code",("$r",role));using var r=q.ExecuteReader();var rows=new List<StaffGrant>();while(r.Read())rows.Add(new(r.GetString(0),r.GetInt64(1)==1));if(name!="Administrator"&&!rows.Any(x=>x.Permission==EmployeeTimeReportGrant))rows.Add(new(EmployeeTimeReportGrant,false));return rows.OrderBy(x=>x.Permission,StringComparer.Ordinal).ToArray();
 }
 // Suggested equivalents of the legacy role responsibilities; no system administration, restricted documents,
 // rates, external posting or financial approval is implicitly assigned. Own work remains project-access scoped.
 static string[] SuggestedRoleGrants(string name)=>name switch
 {
  "Engineer"=>["Work.Own"],
  "Project Manager"=>["Work.Own","Clients.View","Projects.View","Employees.View","Projects.Plan","Projects.Setup","Work.Review","QA.View","QA.Edit","QA.Close","Reports.Operations"],
  "Administrative"=>["Work.Own","Clients.View","Clients.Edit","Contacts.View","Contacts.Edit","Projects.View","Engagements.View","Engagements.Edit","Employees.View","Reports.EmployeeTime"],
  "Financial / Accounting"=>["Work.Own","Clients.View","Projects.View","Employees.View","Billing.Invoices.View","Billing.Invoices.Edit","Billing.Classify","Reports.Financial","Reports.EmployeeTime"],
  _=>throw new ArgumentException("Select a supported non-administrator role.")
 };
 static void SeedSuggestedRoles(SqliteConnection c,SqliteTransaction t,long actor)
 {
  foreach(var name in new[]{"Engineer","Project Manager","Administrative","Financial / Accounting"})
  {
   var role=Convert.ToInt64(Scalar(c,t,"SELECT id FROM roles WHERE name=$n",("$n",name)));
   foreach(var grant in SuggestedRoleGrants(name))
   {
    Exec(c,t,"INSERT OR IGNORE INTO permissions(code) VALUES($p)",("$p",grant));
    Exec(c,t,"INSERT INTO role_permissions(role_id,permission_code,allowed) VALUES($r,$p,1)",("$r",role),("$p",grant));
   }
   Audit(c,t,actor,"InitializeSuggestedRoleGrants","Role",role);
  }
 }
 public IReadOnlyList<string> ReadSuggestedRoleGrants(long role)
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:true);RequireAdministration(c,t);
  var name=Scalar(c,t,"SELECT name FROM roles WHERE id=$r",("$r",role)) as string??throw new ArgumentException("Role unavailable.");
  return SuggestedRoleGrants(name).Where(g=>Convert.ToInt64(Scalar(c,t,"SELECT coalesce((SELECT allowed FROM role_permissions WHERE role_id=$r AND permission_code=$p),0)",("$r",role),("$p",g)))==0).OrderBy(g=>g,StringComparer.Ordinal).ToArray();
 }
 public int ApplySuggestedRoleGrants(long role,IReadOnlyList<string> expectedAdditions)
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:false);var actor=RequireAdministration(c,t);
  var name=Scalar(c,t,"SELECT name FROM roles WHERE id=$r",("$r",role)) as string??throw new ArgumentException("Role unavailable.");
  var additions=SuggestedRoleGrants(name).Where(g=>Convert.ToInt64(Scalar(c,t,"SELECT coalesce((SELECT allowed FROM role_permissions WHERE role_id=$r AND permission_code=$p),0)",("$r",role),("$p",g)))==0).OrderBy(g=>g,StringComparer.Ordinal).ToArray();
  if(!additions.SequenceEqual(expectedAdditions,StringComparer.Ordinal))throw new ArgumentException("Role permissions changed. Review again.");
  foreach(var grant in additions)
  {
   Exec(c,t,"INSERT OR IGNORE INTO permissions(code) VALUES($p)",("$p",grant));
   Exec(c,t,"INSERT INTO role_permissions(role_id,permission_code,allowed) VALUES($r,$p,1) ON CONFLICT(role_id,permission_code) DO UPDATE SET allowed=1",("$r",role),("$p",grant));
   Audit(c,t,actor,"Grant:"+grant,"Role",role);
  }
  if(additions.Length>0)Audit(c,t,actor,"ApplySuggestedRoleGrants","Role",role);
  t.Commit();return additions.Length;
 }
 public void SetStaffGrant(long role,string permission,bool allowed,bool expected)
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:false);var actor=RequireAdministration(c,t);
  if(Scalar(c,t,"SELECT name FROM roles WHERE id=$r",("$r",role)) is not string name||name=="Administrator"||permission is "Administration.Manage" or "Projects.Budget.Record"||(!Grants.Contains(permission)&&permission!="Projects.Budget.View"&&permission!=EmployeeTimeReportGrant))throw new ArgumentException("Protected or unknown grant.");
  if(permission=="Projects.Budget.View"&&((Convert.ToInt64(Scalar(c,t,"PRAGMA user_version")) is not (48 or 49))||Convert.ToInt64(Scalar(c,t,"SELECT count(*) FROM permissions WHERE code=$p",("$p",permission)))!=1))throw new ArgumentException("Budget permission is not enabled.");
  var current=Convert.ToInt64(Scalar(c,t,"SELECT coalesce((SELECT allowed FROM role_permissions WHERE role_id=$r AND permission_code=$p),0)",("$r",role),("$p",permission)))==1;
  if(current!=expected)throw new ArgumentException("Grant changed. Refresh.");
  if(current!=allowed){if(permission==EmployeeTimeReportGrant)Exec(c,t,"INSERT OR IGNORE INTO permissions(code) VALUES($p)",("$p",permission));Exec(c,t,"INSERT INTO role_permissions(role_id,permission_code,allowed) VALUES($r,$p,$a) ON CONFLICT(role_id,permission_code) DO UPDATE SET allowed=excluded.allowed",("$r",role),("$p",permission),("$a",allowed?1:0));Audit(c,t,actor,(allowed?"Grant:":"Revoke:")+permission,"Role",role);}t.Commit();
 }
 public long CreateStaffAccount(string username,long role,string temporaryPassword)
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:false);var actor=RequireAdministration(c,t);
  var id=CreateStaffAccountCore(c,t,actor,username,role,temporaryPassword);t.Commit();return id;
 }
 private static long CreateStaffAccountCore(SqliteConnection c,SqliteTransaction t,long actor,string username,long role,string temporaryPassword)
 {
  var n=Validation.Username(username);
  if(Scalar(c,t,"SELECT name FROM roles WHERE id=$r",("$r",role)) is not string name||name=="Administrator")throw new ArgumentException("Select a non-administrator role.");
  if(Convert.ToInt64(Scalar(c,t,"SELECT count(*) FROM users WHERE normalized_username=$n",("$n",n)))!=0)throw new ArgumentException("Username already exists.");
  var hash=PasswordCodec.Hash(temporaryPassword);
  Exec(c,t,"INSERT INTO users(username,normalized_username,password_hash,role_id,active,force_password_change) VALUES($u,$n,$h,$r,1,1)",("$u",username.Trim()),("$n",n),("$h",hash),("$r",role));
  var id=Last(c,t);Audit(c,t,actor,"CreateStaffAccount","User",id);return id;
 }
 private static void RequireManagedStaff(SqliteConnection c,SqliteTransaction t,long id,long actor,long revision)
 {
  if(id==actor||Convert.ToInt64(Scalar(c,t,"SELECT count(*) FROM users u JOIN roles r ON r.id=u.role_id WHERE u.id=$i AND r.name!='Administrator' AND u.credential_revision=$v",("$i",id),("$v",revision)))!=1)throw new ArgumentException("Account changed or is protected.");
 }
 public void SetStaffAccount(long id,long expectedRevision,long role,bool active)
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:false);var actor=RequireAdministration(c,t);RequireManagedStaff(c,t,id,actor,expectedRevision);
  if(Scalar(c,t,"SELECT name FROM roles WHERE id=$r",("$r",role)) is not string name||name=="Administrator")throw new ArgumentException("Select a non-administrator role.");
  Exec(c,t,"UPDATE users SET role_id=$r,active=$a,credential_revision=credential_revision+1 WHERE id=$i",("$r",role),("$a",active?1:0),("$i",id));Audit(c,t,actor,"UpdateStaffAccount","User",id);t.Commit();
 }
 public void ResetStaffPassword(long id,long expectedRevision,string temporaryPassword)
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:false);var actor=RequireAdministration(c,t);RequireManagedStaff(c,t,id,actor,expectedRevision);
  var hash=PasswordCodec.Hash(temporaryPassword);
  Exec(c,t,"UPDATE users SET password_hash=$h,force_password_change=1,failed_attempts=0,locked_until=0,credential_revision=credential_revision+1 WHERE id=$i",("$h",hash),("$i",id));Audit(c,t,actor,"ResetStaffPassword","User",id);t.Commit();
 }
 // This public credential-only path never creates an authenticated session.
 public bool ChangeRequiredPassword(string username,string temporaryPassword,string newPassword)
 {
  Logout();string n;try{n=Validation.Username(username);}catch(ArgumentException){return false;}
  if(newPassword.Length is <14 or >256||newPassword==temporaryPassword)throw new ArgumentException("Choose a different password of 14–256 characters.");
  using var c=Open();using var t=c.BeginTransaction(deferred:false);
  long id,attempts,locked;string hash;
  using(var q=Command(c,t,"SELECT id,password_hash,failed_attempts,locked_until FROM users WHERE normalized_username=$n AND active=1 AND force_password_change=1",("$n",n)))
  using(var r=q.ExecuteReader()){if(!r.Read())return false;id=r.GetInt64(0);hash=r.GetString(1);attempts=r.GetInt64(2);locked=r.GetInt64(3);}
  var now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();if(locked>now)return false;
  if(!PasswordCodec.Verify(temporaryPassword,hash)){attempts=locked>0&&locked<=now?1:attempts+1;Exec(c,t,"UPDATE users SET failed_attempts=$a,locked_until=$l WHERE id=$i",("$a",attempts),("$l",attempts>=5?now+300:0),("$i",id));Audit(c,t,id,"RequiredPasswordFailed","User",id);t.Commit();return false;}
  var next=PasswordCodec.Hash(newPassword);
  Exec(c,t,"UPDATE users SET password_hash=$h,force_password_change=0,failed_attempts=0,locked_until=0,credential_revision=credential_revision+1 WHERE id=$i",("$h",next),("$i",id));Audit(c,t,id,"RequiredPasswordChanged","User",id);t.Commit();return true;
 }
 private static (string First,string Last,string Email,string Title) ValidateEmployee(EmployeeInput input)=>(Validation.Text(input.First,60,"First name",true),Validation.Text(input.Last,60,"Last name",true),Validation.Text(input.Email,150,"Email"),Validation.Text(input.Title,100,"Title"));
 public IReadOnlyList<EmployeeRecord> ReadEmployees()
 {
  using var c=Open();using var t=c.BeginTransaction();Require(c,t,"Employees.View");using var q=Command(c,t,"SELECT id,employee_no,user_id,first_name,last_name,email,title,active,revision FROM employees ORDER BY last_name,first_name,id LIMIT 501");using var r=q.ExecuteReader();var rows=new List<EmployeeRecord>();while(r.Read()){if(rows.Count==500)throw new ArgumentException("Employee register exceeds development limit.");rows.Add(new(r.GetInt64(0),r.GetString(1),r.IsDBNull(2)?null:r.GetInt64(2),r.GetString(3),r.GetString(4),r.GetString(5),r.GetString(6),r.GetInt64(7)==1,r.GetInt32(8)));}return rows.AsReadOnly();
 }
 public (string Username,string Role,string? EmployeeName,string? EmployeeNumber,bool? EmployeeActive) ReadOwnIdentity()
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:true);var actor=RequireAuthenticatedSession(c,t);
  using var q=Command(c,t,@"SELECT u.username,r.name,e.first_name,e.last_name,e.employee_no,e.active
   FROM users u JOIN roles r ON r.id=u.role_id LEFT JOIN employees e ON e.user_id=u.id WHERE u.id=$i",("$i",actor));
  using var row=q.ExecuteReader();
  if(!row.Read())throw new UnauthorizedAccessException();
  var result=(row.GetString(0),row.GetString(1),row.IsDBNull(2)?null:(row.GetString(2)+" "+row.GetString(3)).Trim(),row.IsDBNull(4)?null:row.GetString(4),row.IsDBNull(5)?(bool?)null:row.GetInt64(5)==1);
  if(row.Read())throw new InvalidOperationException("Ambiguous employee association.");
  return result;
 }
 public (string State,bool CanCreate) ReadOwnWorkProfileStatus()
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:true);var actor=Require(c,t,"Work.Own");
  var value=Scalar(c,t,"SELECT active FROM employees WHERE user_id=$i",("$i",actor));
  var state=value is long active?(active==1?"Active":"Inactive"):"Missing";bool canCreate=false;
  if(state=="Missing"){try{RequireAdministration(c,t);Require(c,t,"Employees.View");Require(c,t,"Employees.Edit");canCreate=true;}catch(UnauthorizedAccessException){}}
  return(state,canCreate);
 }
 public long CreateOwnEmployeeProfile(EmployeeInput input)=>CreateEmployeeCore(input,null,true);
 public long CreateEmployee(EmployeeInput input,long? account=null)=>CreateEmployeeCore(input,account,false);
 public long CreateEmployeeWithAccount(EmployeeInput input,string username,long role,string temporaryPassword)=>CreateEmployeeCore(input,null,false,(username,role,temporaryPassword));
 private long CreateEmployeeCore(EmployeeInput input,long? account,bool own,(string Username,long Role,string Password)? newAccount=null)
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:false);var actor=Require(c,t,"Employees.Edit");Require(c,t,"Employees.View");var v=ValidateEmployee(input);
  if(own){RequireAdministration(c,t);Require(c,t,"Work.Own");if(!input.Active)throw new ArgumentException("Your work profile must be active.");account=actor;}
  if(newAccount.HasValue){RequireAdministration(c,t);if(!input.Active)throw new ArgumentException("New login requires an active employee.");var a=newAccount.Value;account=CreateStaffAccountCore(c,t,actor,a.Username,a.Role,a.Password);}
  if(account.HasValue){RequireAdministration(c,t);if(Convert.ToInt64(Scalar(c,t,"SELECT count(*) FROM users WHERE id=$i AND active=1",("$i",account)))!=1||Convert.ToInt64(Scalar(c,t,"SELECT count(*) FROM employees WHERE user_id=$i",("$i",account)))!=0)throw new ArgumentException("Account unavailable or already linked.");}
  var n=NextNumber(c,t,"Employee","EMP");Exec(c,t,"INSERT INTO employees(employee_no,user_id,first_name,last_name,email,title,active,revision,created_by,created_utc) VALUES($n,$i,$f,$l,$e,$t,$a,1,$by,$u)",("$n",n),("$i",account),("$f",v.First),("$l",v.Last),("$e",v.Email),("$t",v.Title),("$a",input.Active?1:0),("$by",actor),("$u",UtcNow()));var id=Last(c,t);Audit(c,t,actor,"Create","Employee",id);t.Commit();return id;
 }
 public void EditEmployee(long id,int revision,EmployeeInput input)
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:false);var actor=Require(c,t,"Employees.Edit");Require(c,t,"Employees.View");var v=ValidateEmployee(input);
  if(Exec(c,t,"UPDATE employees SET first_name=$f,last_name=$l,email=$e,title=$t,active=$a,revision=revision+1 WHERE id=$i AND revision=$r",("$f",v.First),("$l",v.Last),("$e",v.Email),("$t",v.Title),("$a",input.Active?1:0),("$i",id),("$r",revision))!=1)throw new ArgumentException("Employee changed. Refresh.");Audit(c,t,actor,"Update","Employee",id);t.Commit();
 }
 public IReadOnlyList<EmployeeLicense> ReadEmployeeLicenses(long employee)
 {
  using var c=Open();using var t=c.BeginTransaction();Require(c,t,"Employees.View");using var q=Command(c,t,"SELECT id,employee_id,jurisdiction,license_type,license_number,expires_on,revision FROM employee_licenses WHERE employee_id=$i ORDER BY expires_on,id",("$i",employee));using var r=q.ExecuteReader();var rows=new List<EmployeeLicense>();while(r.Read())rows.Add(new(r.GetInt64(0),r.GetInt64(1),r.GetString(2),r.GetString(3),r.GetString(4),DateOnly.ParseExact(r.GetString(5),"yyyy-MM-dd",CultureInfo.InvariantCulture),r.GetInt32(6)));return rows.AsReadOnly();
 }
 public long CreateEmployeeLicense(long employee,string jurisdiction,string type,string number,DateOnly expires)
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:false);var actor=Require(c,t,"Employees.Edit");Require(c,t,"Employees.View");
  if(expires==DateOnly.MinValue||Convert.ToInt64(Scalar(c,t,"SELECT count(*) FROM employees WHERE id=$i AND active=1",("$i",employee)))!=1)throw new ArgumentException("Active employee and expiration date required.");
  var j=Validation.Text(jurisdiction,80,"Jurisdiction",true);var k=Validation.Text(type,80,"License type",true);var n=Validation.Text(number,80,"License number",true);
  Exec(c,t,"INSERT INTO employee_licenses(employee_id,jurisdiction,license_type,license_number,expires_on,revision) VALUES($i,$j,$t,$n,$d,1)",("$i",employee),("$j",j),("$t",k),("$n",n),("$d",expires.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture)));var id=Last(c,t);Audit(c,t,actor,"Create","EmployeeLicense",id);t.Commit();return id;
 }
 public void RenewEmployeeLicense(long employee,long id,int revision,DateOnly expires)
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:false);var actor=Require(c,t,"Employees.Edit");Require(c,t,"Employees.View");
  if(expires==DateOnly.MinValue||Exec(c,t,"UPDATE employee_licenses SET expires_on=$d,revision=revision+1 WHERE id=$i AND employee_id=$e AND revision=$r AND EXISTS(SELECT 1 FROM employees WHERE id=$e AND active=1)",("$d",expires.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture)),("$i",id),("$e",employee),("$r",revision))!=1)throw new ArgumentException("License changed or employee inactive.");Audit(c,t,actor,"Renew","EmployeeLicense",id);t.Commit();
 }
}
