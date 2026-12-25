"""SQLite layer. Schema is generated from the Access back end (62 tables) plus server-side tables."""
import csv, os, re, sqlite3
from datetime import date, datetime, timedelta, timezone
from pathlib import Path

SEED = Path(__file__).parent / "seed"
LOOKUPS = ["Roles", "Permissions", "RolePermissions", "Activities", "TaskTypes", "ExpenseCategories",
           "PaymentMethods", "ProjectRoles", "ProjectPhaseTypes", "AdditionalServiceTypes",
           "QAReviewTypes", "ProjectPartyRoles"]
NO_AUTO_PK = {"InvoiceSequences", "ProjectDocumentStorageMeta", "CRCBackendInfo", "Settings"}

# columns added to the Access schema by the server (concurrency, workflow, numbering)
EXTRA_COLUMNS = {
    "Proposals": ["ConflictAnswers TEXT", "ConflictCleared INTEGER", "ConflictNote TEXT", "ConflictBy TEXT", "ConflictAt TEXT",
                  "SignedAgreementAttached INTEGER DEFAULT 0", "CreatedBy INTEGER", "CreatedAt TEXT",
                  "RowVersion INTEGER DEFAULT 1", "FolderStatus TEXT DEFAULT 'Pending'", "FeeType TEXT DEFAULT 'Fixed'", "HourlyRate REAL", "Discipline TEXT", "ProjectType TEXT", "FollowUpDate TEXT", "LostCategory TEXT", "LeadSource TEXT", "ReferredBy TEXT", "EstimatedHours REAL", "LetterDate TEXT", "LetterValid TEXT"],
    "SubmittalChecks": ["Kind TEXT DEFAULT 'Submittal'", "ProposalID INTEGER", "Note TEXT"],
    "Projects": ["EstimatedHours REAL", "AgencyReason TEXT", "Stage TEXT", "StageSince TEXT", "Discipline TEXT", "CancelReason TEXT", "FeeType TEXT DEFAULT 'Fixed'", "HourlyRate REAL", "Restricted INTEGER DEFAULT 0", "ProposalID INTEGER", "WorkAuthorized INTEGER DEFAULT 0", "WorkAuthorizedBy TEXT",
                 "WorkAuthorizedAt TEXT", "RowVersion INTEGER DEFAULT 1", "FolderStatus TEXT DEFAULT 'Pending'"],
    "Contacts": ["Firm TEXT", "Role TEXT"],
    "TimeEntries": ["RowVersion INTEGER DEFAULT 1", "CreatedByUserID INTEGER", "ExportBatchID INTEGER"],
    "Expenses": ["CreatedByUserID INTEGER", "Miles REAL", "ExportBatchID INTEGER"],
    "ExportBatches": ["UndoneAt TEXT", "UndoneBy TEXT", "UndoReason TEXT", "PayrollSnap INTEGER"],
    "Users": ["LastLoginAt TEXT"],
    "Employees": ["TimeMethod TEXT DEFAULT 'Report'", "Exempt INTEGER DEFAULT 1", "VacationHoursYear REAL", "SickHoursYear REAL", "SelfApprove INTEGER DEFAULT 0", "ClockSince TEXT", "EndDate TEXT", "EmergencyRelation TEXT", "WeeklyHours REAL"],
    "ProjectDocuments": ["EngagementNo TEXT", "StorageArea TEXT", "Sha256 TEXT", "Subfolder TEXT", "AddedByUserID INTEGER", "ChangeOrderID INTEGER"],
}
SERVER_DDL = """
CREATE TABLE IF NOT EXISTS TimeCards(EmployeeID INTEGER NOT NULL, WorkDate TEXT NOT NULL, StartTime TEXT NOT NULL, EndTime TEXT NOT NULL, LunchMin INTEGER NOT NULL DEFAULT 0, PRIMARY KEY(EmployeeID, WorkDate));
CREATE TABLE IF NOT EXISTS LeavePayouts(PayoutID INTEGER PRIMARY KEY AUTOINCREMENT, EmployeeID INTEGER NOT NULL, Year INTEGER NOT NULL, LeaveType TEXT NOT NULL, Hours REAL NOT NULL, PaidDate TEXT NOT NULL, RecordedBy INTEGER);
CREATE TABLE IF NOT EXISTS ExportBatches(BatchID INTEGER PRIMARY KEY AUTOINCREMENT, Kind TEXT NOT NULL, CreatedAt TEXT NOT NULL, CreatedBy TEXT, PeriodStart TEXT, PeriodEnd TEXT, Details TEXT);
CREATE TABLE IF NOT EXISTS SessionViews(TokenHash TEXT PRIMARY KEY, ViewRole TEXT NOT NULL);
CREATE TABLE IF NOT EXISTS Consultants(ConsultantID INTEGER PRIMARY KEY AUTOINCREMENT, CompanyName TEXT NOT NULL, Service TEXT, ContactName TEXT, Phone TEXT, Email TEXT, LicenseNo TEXT, LicenseExpires TEXT,
  ProfessionalExpires TEXT, GeneralExpires TEXT, WorkersExpires TEXT, W9 INTEGER NOT NULL DEFAULT 0, Inactive INTEGER NOT NULL DEFAULT 0, Notes TEXT, CreatedAt TEXT, CreatedBy TEXT);
CREATE TABLE IF NOT EXISTS ProjectConsultants(ProjectConsultantID INTEGER PRIMARY KEY AUTOINCREMENT, ProjectID INTEGER NOT NULL, ConsultantID INTEGER NOT NULL, Scope TEXT NOT NULL, Fee REAL, SignedDate TEXT, DueDate TEXT, ReceivedDate TEXT,
  Cancelled INTEGER NOT NULL DEFAULT 0, Notes TEXT, CreatedAt TEXT, CreatedBy TEXT);
CREATE TABLE IF NOT EXISTS EmployeeRates(RateID INTEGER PRIMARY KEY AUTOINCREMENT, EmployeeID INTEGER NOT NULL, StartDate TEXT NOT NULL, BillableRate REAL, CostRate REAL, Reason TEXT, CreatedAt TEXT, CreatedBy TEXT, UNIQUE(EmployeeID,StartDate));
CREATE TABLE IF NOT EXISTS HRItems(ItemID INTEGER PRIMARY KEY AUTOINCREMENT, EmployeeID INTEGER NOT NULL, List TEXT NOT NULL, Title TEXT NOT NULL, DueDate TEXT, DoneDate TEXT, DoneBy TEXT, NotNeeded INTEGER NOT NULL DEFAULT 0);
CREATE TABLE IF NOT EXISTS Training(TrainingID INTEGER PRIMARY KEY AUTOINCREMENT, EmployeeID INTEGER NOT NULL, Course TEXT NOT NULL, CompletedDate TEXT, NextDue TEXT, Notes TEXT);
CREATE TABLE IF NOT EXISTS PlannedHours(PlanID INTEGER PRIMARY KEY AUTOINCREMENT, ProjectID INTEGER NOT NULL, EmployeeID INTEGER NOT NULL, WeekStart TEXT NOT NULL, Hours REAL NOT NULL, UNIQUE(ProjectID,EmployeeID,WeekStart));
CREATE TABLE IF NOT EXISTS MileageRates(StartDate TEXT PRIMARY KEY, Rate REAL NOT NULL);
CREATE TABLE IF NOT EXISTS SubmittalChecks(CheckID INTEGER PRIMARY KEY AUTOINCREMENT, ProjectID INTEGER NOT NULL, Heading TEXT, Title TEXT NOT NULL, State TEXT NOT NULL DEFAULT 'open', DoneBy TEXT, DoneAt TEXT);
CREATE TABLE IF NOT EXISTS LetterTemplates(TemplateID INTEGER PRIMARY KEY AUTOINCREMENT, Kind TEXT NOT NULL, Name TEXT NOT NULL, FileName TEXT NOT NULL, Data BLOB NOT NULL, UpdatedAt TEXT, UpdatedBy TEXT);
CREATE TABLE IF NOT EXISTS SiteVisits(VisitID INTEGER PRIMARY KEY AUTOINCREMENT, ProjectID INTEGER NOT NULL, VisitNo INTEGER NOT NULL, VisitDate TEXT NOT NULL, EmployeeID INTEGER, Purpose TEXT, Present TEXT, Observed TEXT NOT NULL,
  FollowUp TEXT, FollowUpDate TEXT, FollowUpDone INTEGER NOT NULL DEFAULT 0, CreatedAt TEXT, CreatedBy TEXT);
CREATE TABLE IF NOT EXISTS Lessons(LessonID INTEGER PRIMARY KEY AUTOINCREMENT, Agency TEXT, Discipline TEXT NOT NULL, ProjectType TEXT, Lesson TEXT NOT NULL, ProjectID INTEGER, CreatedAt TEXT, CreatedBy TEXT);
CREATE TABLE IF NOT EXISTS Renewals(RenewalID INTEGER PRIMARY KEY AUTOINCREMENT, Name TEXT NOT NULL, Provider TEXT, ExpiresDate TEXT NOT NULL, RemindDays INTEGER NOT NULL DEFAULT 45, Notes TEXT);
CREATE TABLE IF NOT EXISTS CustomFields(FieldID INTEGER PRIMARY KEY AUTOINCREMENT, Form TEXT NOT NULL, Label TEXT NOT NULL, Code TEXT NOT NULL, Kind TEXT NOT NULL, Choices TEXT, Discipline TEXT, SortNo INTEGER NOT NULL DEFAULT 0, Active INTEGER NOT NULL DEFAULT 1, UNIQUE(Form,Code));
CREATE TABLE IF NOT EXISTS CustomValues(FieldID INTEGER NOT NULL, RecordID INTEGER NOT NULL, Value TEXT NOT NULL, PRIMARY KEY(FieldID,RecordID));
CREATE TABLE IF NOT EXISTS ClosedDays(Day TEXT PRIMARY KEY, Name TEXT NOT NULL);
CREATE TABLE IF NOT EXISTS Updates(UpdateID INTEGER PRIMARY KEY AUTOINCREMENT, ProjectID INTEGER, ProposalID INTEGER, Text TEXT NOT NULL, CreatedAt TEXT, CreatedBy TEXT, UserID INTEGER);
CREATE TABLE IF NOT EXISTS Permits(PermitID INTEGER PRIMARY KEY AUTOINCREMENT, ProjectID INTEGER NOT NULL, Agency TEXT NOT NULL, PermitType TEXT, PermitNo TEXT, ApprovedDate TEXT, ExpiresDate TEXT, Withdrawn INTEGER NOT NULL DEFAULT 0, Notes TEXT, CreatedAt TEXT, CreatedBy TEXT);
CREATE TABLE IF NOT EXISTS PlanCheckRounds(RoundID INTEGER PRIMARY KEY AUTOINCREMENT, PermitID INTEGER NOT NULL, RoundNo INTEGER NOT NULL, SubmittedDate TEXT NOT NULL, ExpectedDate TEXT, CommentsDate TEXT, ResponseDue TEXT, Notes TEXT, UNIQUE(PermitID,RoundNo));
CREATE TABLE IF NOT EXISTS ProjectLog(LogID INTEGER PRIMARY KEY AUTOINCREMENT, ProjectID INTEGER NOT NULL, Kind TEXT NOT NULL, Seq INTEGER NOT NULL, LogNo TEXT NOT NULL, RefNo TEXT, Title TEXT NOT NULL, FromParty TEXT, ReceivedDate TEXT NOT NULL,
  DueDate TEXT, AssignedEmployeeID INTEGER, AnsweredDate TEXT, Result TEXT, Notes TEXT, CreatedAt TEXT, CreatedBy TEXT, UNIQUE(ProjectID,Kind,Seq));
CREATE TABLE IF NOT EXISTS PayrollReported(BatchID INTEGER NOT NULL, EmployeeID INTEGER NOT NULL, WorkDate TEXT NOT NULL, Kind TEXT NOT NULL, Hours REAL NOT NULL, Late INTEGER NOT NULL DEFAULT 0, PRIMARY KEY(BatchID,EmployeeID,WorkDate,Kind));
CREATE TABLE IF NOT EXISTS Company(Id INTEGER PRIMARY KEY CHECK(Id=1), CompanyUid TEXT NOT NULL, Name TEXT NOT NULL,
  TimeZone TEXT NOT NULL DEFAULT 'America/Los_Angeles', SchemaVersion INTEGER NOT NULL, CreatedAt TEXT NOT NULL);
CREATE TABLE IF NOT EXISTS NumberSequences(Year INTEGER PRIMARY KEY, LastNumber INTEGER NOT NULL);
CREATE TABLE IF NOT EXISTS ProposalSequences(Year INTEGER PRIMARY KEY, LastNumber INTEGER NOT NULL);
CREATE TABLE IF NOT EXISTS Sessions(TokenHash TEXT PRIMARY KEY, UserID INTEGER NOT NULL, CreatedAt TEXT NOT NULL,
  ExpiresAt TEXT NOT NULL, LastSeenAt TEXT NOT NULL DEFAULT '');
CREATE TABLE IF NOT EXISTS LoginAttempts(UserKey TEXT PRIMARY KEY, Fails INTEGER NOT NULL, LockedUntil TEXT);
CREATE TABLE IF NOT EXISTS IdempotencyKeys(Key TEXT NOT NULL, UserID INTEGER NOT NULL, Route TEXT NOT NULL,
  Status INTEGER NOT NULL, Response TEXT NOT NULL, CreatedAt TEXT NOT NULL, PRIMARY KEY(Key,UserID,Route));
CREATE TABLE IF NOT EXISTS TimeOff(TimeOffID INTEGER PRIMARY KEY AUTOINCREMENT, EmployeeID INTEGER NOT NULL, StartDate TEXT NOT NULL, EndDate TEXT NOT NULL,
  HoursPerDay REAL NOT NULL DEFAULT 8, LeaveType TEXT NOT NULL, Reason TEXT, Status TEXT NOT NULL DEFAULT 'Pending', DecidedByUserID INTEGER, DecidedAt TEXT,
  DecisionNote TEXT, CreatedAt TEXT NOT NULL, CHECK(LeaveType IN ('Vacation','Sick','Unpaid')), CHECK(EndDate>=StartDate));
CREATE TABLE IF NOT EXISTS WeekReviews(WeekStart TEXT NOT NULL, EmployeeID INTEGER NOT NULL, SubmittedAt TEXT, Status TEXT NOT NULL, DecidedByUserID INTEGER, DecidedAt TEXT, Notes TEXT,
  PRIMARY KEY(WeekStart,EmployeeID));
CREATE TABLE IF NOT EXISTS EngagementFolders(Number TEXT PRIMARY KEY, AdminPath TEXT, ProjectPath TEXT,
  Status TEXT NOT NULL, Detail TEXT, UpdatedAt TEXT NOT NULL);
"""

def _convert_schema():
    sql = (SEED / "be_schema.sql").read_text(encoding="utf-8", errors="replace")
    out = []
    for m in re.finditer(r"CREATE TABLE `(\w+)`\s*\((.*?)\n\);", sql, re.S):
        name, body = m.group(1), m.group(2)
        cols = []
        for line in body.strip().splitlines():
            mm = re.match(r"\s*`(\w+)`\s+([A-Za-z]+)", line)
            if mm:
                cols.append((mm.group(1), mm.group(2)))
        defs = []
        for i, (c, t) in enumerate(cols):
            t = {"varchar": "TEXT", "DateTime": "TEXT", "TEXT": "TEXT", "REAL": "REAL", "INTEGER": "INTEGER"}.get(t, "TEXT")
            if i == 0 and name not in NO_AUTO_PK and t == "INTEGER" and c.endswith("ID"):
                defs.append(f'"{c}" INTEGER PRIMARY KEY AUTOINCREMENT')
            else:
                defs.append(f'"{c}" {t}')
        for extra in EXTRA_COLUMNS.get(name, []):
            defs.append(extra)
        out.append(f'CREATE TABLE IF NOT EXISTS "{name}" ({", ".join(defs)});')
    return "\n".join(out)

INDEXES = """
CREATE UNIQUE INDEX IF NOT EXISTS ux_settings ON Settings(SettingName);
CREATE UNIQUE INDEX IF NOT EXISTS ux_proposal_no ON Proposals(ProposalNo);
CREATE UNIQUE INDEX IF NOT EXISTS ux_project_no ON Projects(ProjectNo);
CREATE UNIQUE INDEX IF NOT EXISTS ux_project_proposal ON Projects(ProposalID) WHERE ProposalID IS NOT NULL;
CREATE UNIQUE INDEX IF NOT EXISTS ux_user_name ON Users(UserName COLLATE NOCASE);
CREATE UNIQUE INDEX IF NOT EXISTS ux_client_no ON Clients(ClientNo);
CREATE UNIQUE INDEX IF NOT EXISTS ux_employee_no ON Employees(EmployeeNo);
CREATE INDEX IF NOT EXISTS ix_time_emp_date ON TimeEntries(EmployeeID, WorkDate);
CREATE UNIQUE INDEX IF NOT EXISTS ux_open_clock ON AttendanceSessions(EmployeeID) WHERE ClockOut IS NULL;
CREATE UNIQUE INDEX IF NOT EXISTS ux_time_cell ON TimeEntries(EmployeeID,WorkDate,COALESCE(ProjectID,0),COALESCE(Activity,'')) WHERE ApprovalStatus IN ('Draft','Pending','Approved');
CREATE INDEX IF NOT EXISTS ix_doc_eng ON ProjectDocuments(EngagementNo);
CREATE UNIQUE INDEX IF NOT EXISTS ux_assign_open ON ProjectAssignments(ProjectID,EmployeeID) WHERE AssignmentEnd IS NULL;
CREATE INDEX IF NOT EXISTS ix_assign ON ProjectAssignments(EmployeeID, ProjectID);
"""

def connect(path):
    c = sqlite3.connect(path, timeout=15, isolation_level=None)
    c.row_factory = sqlite3.Row
    c.execute("PRAGMA journal_mode=WAL"); c.execute("PRAGMA foreign_keys=ON"); c.execute("PRAGMA busy_timeout=15000")
    c.execute("PRAGMA synchronous=FULL")
    return c

SCHEMA_VERSION = 1

def add_missing_columns(c):
    """Upgrade older databases: CREATE TABLE IF NOT EXISTS never adds columns, so add any that are missing."""
    for table, extras in EXTRA_COLUMNS.items():
        have = {r[1].lower() for r in c.execute(f'PRAGMA table_info("{table}")')}
        for ex in extras:
            if ex.split()[0].strip('"').lower() not in have:
                c.execute(f'ALTER TABLE "{table}" ADD COLUMN {ex}')

def create_schema(c):
    c.executescript(_convert_schema()); c.executescript(SERVER_DDL)
    add_missing_columns(c)
    c.executescript(INDEXES)

def seed_lookups(c):
    for t in LOOKUPS:
        f = SEED / f"{t}.csv"
        with open(f, newline="", encoding="utf-8") as fh:
            rows = list(csv.DictReader(fh))
        if not rows: continue
        cols = list(rows[0].keys())
        c.executemany(f'INSERT OR IGNORE INTO "{t}"({",".join(chr(34)+k+chr(34) for k in cols)}) VALUES({",".join("?"*len(cols))})',
                      [[(v if v != "" else None) for v in r.values()] for r in rows])
    with open(SEED / "Settings.csv", newline="", encoding="utf-8") as fh:
        for r in csv.DictReader(fh):
            c.execute("INSERT OR IGNORE INTO Settings VALUES(?,?)", (r["SettingName"], r["SettingValue"]))
    c.execute("INSERT OR IGNORE INTO Settings VALUES('ProjectVisibility','All')")
    c.execute("INSERT OR IGNORE INTO Settings VALUES('MileageRate','0.70')")
    c.execute("INSERT OR IGNORE INTO Settings VALUES('RequireConflict','1')")


ROLE_FIXES = {"Permits.Edit": ("Administrator", "Management / Principal", "Project Manager", "Engineer", "Administrative"),
              "Consultants.Edit": ("Administrator", "Management / Principal", "Project Manager", "Administrative"),
              "TimeEntries.View": ("Administrative", "HR", "Financial / Accounting"), "TimeEntries.Edit": ("Administrative", "HR", "Financial / Accounting"),   # everyone who works must be able to report hours
              "Expenses.View": ("HR",), "Expenses.Edit": ("HR", "Financial / Accounting"),
              "Reports.EmployeeTime": ("Financial / Accounting",), "Expenses.Admin": ("Financial / Accounting",),                                              # the bookkeeper runs the finance export
              "Projects.Admin": ("Management / Principal",)}                                                                                                # a principal can authorize work


def set_permission(c, role_id, code, allowed):
    """Rows are switched off, not deleted: the start-up repairs add missing rows but must respect what an administrator turned off."""
    p = c.execute("SELECT PermissionID FROM Permissions WHERE PermissionCode=?", (code,)).fetchone()[0]
    if not c.execute("UPDATE RolePermissions SET Allowed=? WHERE RoleID=? AND PermissionID=?", (allowed, role_id, p)).rowcount: c.execute("INSERT INTO RolePermissions(RoleID,PermissionID,Allowed) VALUES(?,?,?)", (role_id, p, allowed))


def repair_roles(c, only=None):
    """Gives the built-in roles what the original Access table left out. A role that an administrator has edited is never touched."""
    for code, names in ROLE_FIXES.items():
        for rn in names:
            r = c.execute("SELECT RoleID FROM Roles WHERE RoleName=?", (rn,)).fetchone()
            if r and rn in (only or (rn,)) and not c.execute("SELECT 1 FROM Settings WHERE SettingName=?", ("RoleEdited:" + rn,)).fetchone(): set_permission(c, r[0], code, 1)


def reset_role(c, name):
    """Back to how the role came: the original table plus the repairs."""
    rid = c.execute("SELECT RoleID FROM Roles WHERE RoleName=?", (name,)).fetchone()[0]
    rd = lambda t: list(csv.DictReader(open(SEED / (t + ".csv"), encoding="utf-8-sig", newline="")))
    codes = {p["PermissionID"]: p["PermissionCode"] for p in rd("Permissions")}; seed = next(r["RoleID"] for r in rd("Roles") if r["RoleName"] == name)
    c.execute("UPDATE RolePermissions SET Allowed=0 WHERE RoleID=?", (rid,)); c.execute("DELETE FROM Settings WHERE SettingName=?", ("RoleEdited:" + name,))
    for r in rd("RolePermissions"):
        if r["RoleID"] == seed and r["Allowed"] not in ("0", "", "False"): set_permission(c, rid, codes[r["PermissionID"]], 1)
    if name in ("Management / Principal", "Financial / Accounting"):
        for code in ("Expenses.Approve", "Expenses.View"): set_permission(c, rid, code, 1)
    repair_roles(c, (name,))


def upgrade(c):
    """Run on every start: bring an older database up to the current layout without touching data."""
    c.executescript(SERVER_DDL)
    add_missing_columns(c)
    c.executescript(INDEXES)
    # Expenses.Approve: who may approve (review) expenses; Expenses.Admin keeps edit-for-others. Safe to repeat.
    c.execute("INSERT INTO Permissions(PermissionCode,Area,ActionName,Description,PermissionGroup) SELECT 'Expenses.Approve','Expenses','Approve','Approve (review) expenses and mileage and reopen them before export','Employee / Self-Service' WHERE NOT EXISTS(SELECT 1 FROM Permissions WHERE PermissionCode='Expenses.Approve')")
    for rn in ("Administrator", "Management / Principal", "Financial / Accounting"):
        for code in ("Expenses.Approve", "Expenses.View"):
            c.execute("""INSERT INTO RolePermissions(RoleID,PermissionID,Allowed) SELECT r.RoleID,p.PermissionID,1 FROM Roles r,Permissions p WHERE r.RoleName=? AND p.PermissionCode=?
                         AND NOT EXISTS(SELECT 1 FROM RolePermissions x WHERE x.RoleID=r.RoleID AND x.PermissionID=p.PermissionID)""", (rn, code))
    for code, area, what in (("Permits.Edit", "Permits", "Update permits, plan check rounds, RFIs and submittals"), ("Consultants.Edit", "Consultants", "Update the consultant list and project agreements")):
        c.execute("INSERT INTO Permissions(PermissionCode,Area,ActionName,Description,PermissionGroup) SELECT ?,?,'Edit',?,'Projects' WHERE NOT EXISTS(SELECT 1 FROM Permissions WHERE PermissionCode=?)", (code, area, what, code))
    repair_roles(c)
    # name, address, discipline and type are one fact kept on both the proposal and its project. Until December 2026 only the project could be corrected after acceptance, so the project is right. Once.
    if not c.execute("SELECT 1 FROM Settings WHERE SettingName='LinkedFieldsFixed'").fetchone():
        c.execute("""UPDATE Proposals SET (ProjectSummary,ProjectLocationText,Discipline,ProjectType)=(SELECT COALESCE(NULLIF(j.ProjectName,''),Proposals.ProjectSummary),COALESCE(NULLIF(j.ProjectAddress,''),Proposals.ProjectLocationText),j.Discipline,j.ProjectType
                     FROM Projects j WHERE j.ProjectID=Proposals.ProjectID) WHERE ProjectID IN (SELECT ProjectID FROM Projects)""")
        c.execute("INSERT INTO Settings VALUES('LinkedFieldsFixed','1')")
    # exports made before PayrollReported existed: rebuild what each payroll file held (approved at or before the export). Runs once per batch.
    for b in c.execute("SELECT BatchID,CreatedAt,PeriodStart,PeriodEnd FROM ExportBatches WHERE Kind='finance' AND PayrollSnap IS NULL").fetchall():
        bid, made, a, z = b[0], b[1], b[2], b[3]
        c.execute("""INSERT OR IGNORE INTO PayrollReported(BatchID,EmployeeID,WorkDate,Kind,Hours) SELECT ?,EmployeeID,WorkDate,'Work',SUM(Hours) FROM TimeEntries
                     WHERE ApprovalStatus='Approved' AND WorkDate BETWEEN ? AND ? AND COALESCE(ApprovalDate,'')<=? GROUP BY EmployeeID,WorkDate""", (bid, a, z, made))
        for o in c.execute("SELECT EmployeeID,StartDate,EndDate,HoursPerDay,LeaveType FROM TimeOff WHERE Status='Approved' AND StartDate<=? AND EndDate>=? AND COALESCE(DecidedAt,'')<=?", (z, a, made)).fetchall():
            d, last = max(date.fromisoformat(o[1]), date.fromisoformat(a)), min(date.fromisoformat(o[2]), date.fromisoformat(z))
            while d <= last:
                if d.weekday() < 5: c.execute("INSERT OR IGNORE INTO PayrollReported(BatchID,EmployeeID,WorkDate,Kind,Hours) VALUES(?,?,?,?,?)", (bid, o[0], d.isoformat(), o[4], o[3]))
                d += timedelta(days=1)
        c.execute("UPDATE ExportBatches SET PayrollSnap=1 WHERE BatchID=?", (bid,))
    # contacts no longer show a separate Title: keep any old title by using it as the Role (safe to repeat)
    c.execute("UPDATE Contacts SET Role=SUBSTR(TRIM(Title),1,40) WHERE (Role IS NULL OR TRIM(Role)='') AND Title IS NOT NULL AND TRIM(Title)<>''")
    for k, v in (("ProjectVisibility", "All"), ("MileageRate", "0.70"), ("RequireConflict", "1"), ("OvertimeRule", "CA"), ("VacationHoursYear", "80"), ("SickHoursYear", "40")):
        c.execute("INSERT OR IGNORE INTO Settings VALUES(?,?)", (k, v))
    now = datetime.now(timezone.utc); stamp = lambda days: (now - timedelta(days=days)).strftime("%Y-%m-%d %H:%M:%S")          # old sign-ins and retry keys are of no use
    c.execute("DELETE FROM Sessions WHERE ExpiresAt<?", (stamp(1),)); c.execute("DELETE FROM IdempotencyKeys WHERE CreatedAt<?", (stamp(30),))
    c.commit()
