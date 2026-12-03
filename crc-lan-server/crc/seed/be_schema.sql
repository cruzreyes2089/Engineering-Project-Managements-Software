-- ----------------------------------------------------------
-- MDB Tools - A library for reading MS Access database files
-- Copyright (C) 2000-2011 Brian Bruns and others.
-- Files in libmdb are licensed under LGPL and the utilities under
-- the GPL, see COPYING.LIB and COPYING files respectively.
-- Check out http://mdbtools.sourceforge.net
-- ----------------------------------------------------------

-- That file uses encoding UTF-8

CREATE TABLE `Activities`
 (
	`ActivityID`			INTEGER, 
	`ActivityName`			varchar, 
	`IsActive`			INTEGER, 
	`SortOrder`			INTEGER
);

CREATE TABLE `AdditionalServiceHistory`
 (
	`AdditionalServiceHistoryID`			INTEGER, 
	`AdditionalServiceID`			INTEGER, 
	`ActionType`			varchar, 
	`FromStatus`			varchar, 
	`ToStatus`			varchar, 
	`ActionByUserID`			INTEGER, 
	`ActionDate`			DateTime, 
	`Notes`			TEXT
);

CREATE TABLE `AdditionalServices`
 (
	`AdditionalServiceID`			INTEGER, 
	`AdditionalServiceNo`			varchar, 
	`ProjectID`			INTEGER, 
	`ProjectPhaseID`			INTEGER, 
	`AdditionalServiceTypeID`			INTEGER, 
	`Title`			varchar, 
	`Status`			varchar, 
	`IdentifiedDate`			DateTime, 
	`RequestedBy`			varchar, 
	`ProjectManagerID`			INTEGER, 
	`OriginalScope`			TEXT, 
	`AdditionalScope`			TEXT, 
	`EstimatedHours`			REAL, 
	`BillingApproach`			varchar, 
	`AuthorizationRequired`			INTEGER, 
	`EstimatedFee`			REAL, 
	`ApprovedFee`			REAL, 
	`AuthorizationDate`			DateTime, 
	`AuthorizationReference`			varchar, 
	`AuthorizedBy`			varchar, 
	`StartDate`			DateTime, 
	`CompletedDate`			DateTime, 
	`BilledDate`			DateTime, 
	`BillingReference`			varchar, 
	`ClosedDate`			DateTime, 
	`Notes`			TEXT, 
	`CreatedByUserID`			INTEGER, 
	`CreatedAt`			DateTime, 
	`UpdatedByUserID`			INTEGER, 
	`UpdatedAt`			DateTime
);

CREATE TABLE `AdditionalServiceTypes`
 (
	`AdditionalServiceTypeID`			INTEGER, 
	`TypeCode`			varchar, 
	`TypeName`			varchar, 
	`SortOrder`			INTEGER, 
	`IsActive`			INTEGER
);

CREATE TABLE `AttendanceAudit`
 (
	`AttendanceAuditID`			INTEGER, 
	`AttendanceID`			INTEGER, 
	`EmployeeID`			INTEGER, 
	`ActionType`			varchar, 
	`OldClockIn`			DateTime, 
	`NewClockIn`			DateTime, 
	`OldClockOut`			DateTime, 
	`NewClockOut`			DateTime, 
	`Reason`			TEXT, 
	`ChangedByUserID`			INTEGER, 
	`ChangedAt`			DateTime
);

CREATE TABLE `AttendanceSessions`
 (
	`AttendanceID`			INTEGER, 
	`EmployeeID`			INTEGER, 
	`ClockIn`			DateTime, 
	`ClockOut`			DateTime, 
	`ClockInUserID`			INTEGER, 
	`ClockOutUserID`			INTEGER, 
	`CreatedAt`			DateTime, 
	`ModifiedAt`			DateTime, 
	`Adjusted`			INTEGER, 
	`AdjustedByUserID`			INTEGER, 
	`AdjustmentReason`			TEXT
);

CREATE TABLE `AuditLog`
 (
	`AuditID`			INTEGER, 
	`UserID`			INTEGER, 
	`EventDate`			DateTime, 
	`ActionType`			varchar, 
	`TableName`			varchar, 
	`RecordID`			INTEGER, 
	`Details`			TEXT
);

CREATE TABLE `BillingReviewAudit`
 (
	`BillingReviewAuditID`			INTEGER, 
	`RecordType`			varchar, 
	`RecordID`			INTEGER, 
	`ActionDate`			DateTime, 
	`ActionByUserID`			INTEGER, 
	`OldBillable`			INTEGER, 
	`NewBillable`			INTEGER, 
	`OldBillingRate`			REAL, 
	`NewBillingRate`			REAL, 
	`OldReimbursable`			INTEGER, 
	`NewReimbursable`			INTEGER, 
	`Notes`			varchar
);

CREATE TABLE `ClientAdvanceAccounts`
 (
	`AdvanceAccountID`			INTEGER, 
	`AdvanceAccountNo`			varchar, 
	`ProjectID`			INTEGER, 
	`Status`			varchar, 
	`OpenedDate`			DateTime, 
	`AccountNotes`			TEXT, 
	`ClosedDate`			DateTime, 
	`ClosedByUserID`			INTEGER, 
	`CreatedByUserID`			INTEGER, 
	`CreatedAt`			DateTime, 
	`UpdatedByUserID`			INTEGER, 
	`UpdatedAt`			DateTime
);

CREATE TABLE `ClientAdvanceAudit`
 (
	`ClientAdvanceAuditID`			INTEGER, 
	`AdvanceAccountID`			INTEGER, 
	`ActionType`			varchar, 
	`FromStatus`			varchar, 
	`ToStatus`			varchar, 
	`ActionByUserID`			INTEGER, 
	`ActionDate`			DateTime, 
	`Notes`			TEXT
);

CREATE TABLE `ClientAdvanceTransactions`
 (
	`AdvanceTransactionID`			INTEGER, 
	`AdvanceAccountID`			INTEGER, 
	`TransactionNo`			varchar, 
	`TransactionDate`			DateTime, 
	`TransactionType`			varchar, 
	`Amount`			REAL, 
	`InvoiceID`			INTEGER, 
	`PaymentID`			INTEGER, 
	`Method`			varchar, 
	`ReferenceNo`			varchar, 
	`Notes`			TEXT, 
	`ReversalOfTransactionID`			INTEGER, 
	`CreatedByUserID`			INTEGER, 
	`CreatedAt`			DateTime
);

CREATE TABLE `Clients`
 (
	`ClientID`			INTEGER, 
	`ClientNo`			varchar, 
	`ClientType`			varchar, 
	`CompanyName`			varchar, 
	`FirstName`			varchar, 
	`LastName`			varchar, 
	`Email`			varchar, 
	`Phone`			varchar, 
	`Address1`			varchar, 
	`Address2`			varchar, 
	`City`			varchar, 
	`State`			varchar, 
	`Zip`			varchar, 
	`Status`			varchar, 
	`Notes`			TEXT, 
	`CreatedAt`			DateTime
);

CREATE TABLE `Contacts`
 (
	`ContactID`			INTEGER, 
	`ClientID`			INTEGER, 
	`FirstName`			varchar, 
	`LastName`			varchar, 
	`Title`			varchar, 
	`Email`			varchar, 
	`Phone`			varchar, 
	`IsPrimary`			INTEGER
);

CREATE TABLE `Contracts`
 (
	`ContractID`			INTEGER, 
	`ProjectID`			INTEGER, 
	`ContractNo`			varchar, 
	`ContractDate`			DateTime, 
	`ContractAmount`			REAL, 
	`RetainerAmount`			REAL, 
	`BillingTerms`			varchar, 
	`Status`			varchar
);

CREATE TABLE `Employees`
 (
	`EmployeeID`			INTEGER, 
	`EmployeeNo`			varchar, 
	`FirstName`			varchar, 
	`LastName`			varchar, 
	`JobTitle`			varchar, 
	`Email`			varchar, 
	`Phone`			varchar, 
	`HireDate`			DateTime, 
	`Status`			varchar, 
	`BillableRate`			REAL, 
	`CostRate`			REAL, 
	`EmergencyName`			varchar, 
	`EmergencyPhone`			varchar, 
	`LicenseType`			varchar, 
	`LicenseNo`			varchar, 
	`LicenseExpiration`			DateTime, 
	`Notes`			TEXT
);

CREATE TABLE `ExpenseCategories`
 (
	`ExpenseCategoryID`			INTEGER, 
	`CategoryName`			varchar, 
	`IsActive`			INTEGER, 
	`SortOrder`			INTEGER
);

CREATE TABLE `Expenses`
 (
	`ExpenseID`			INTEGER, 
	`ProjectID`			INTEGER, 
	`EmployeeID`			INTEGER, 
	`ExpenseDate`			DateTime, 
	`Category`			varchar, 
	`Vendor`			varchar, 
	`Amount`			REAL, 
	`Reimbursable`			INTEGER, 
	`Billable`			INTEGER, 
	`Description`			TEXT, 
	`FinancialReviewed`			INTEGER, 
	`FinancialReviewedByUserID`			INTEGER, 
	`FinancialReviewDate`			DateTime
);

CREATE TABLE `InvoiceEditAudit`
 (
	`InvoiceEditAuditID`			INTEGER, 
	`InvoiceID`			INTEGER, 
	`ChangedAt`			DateTime, 
	`ChangedByUserID`			INTEGER, 
	`OldInvoiceDate`			DateTime, 
	`NewInvoiceDate`			DateTime, 
	`OldDueDate`			DateTime, 
	`NewDueDate`			DateTime, 
	`OldAmount`			REAL, 
	`NewAmount`			REAL, 
	`OldStatus`			varchar, 
	`NewStatus`			varchar, 
	`OldDescription`			TEXT, 
	`NewDescription`			TEXT, 
	`OldNotes`			TEXT, 
	`NewNotes`			TEXT, 
	`OldSentDate`			DateTime, 
	`NewSentDate`			DateTime, 
	`ChangeSummary`			TEXT
);

CREATE TABLE `InvoiceReminderLog`
 (
	`ReminderID`			INTEGER, 
	`InvoiceID`			INTEGER, 
	`RecipientEmail`			varchar, 
	`ReminderStage`			varchar, 
	`PreparedAt`			DateTime, 
	`SentAt`			DateTime, 
	`PreparedByUserID`			INTEGER, 
	`TransportMethod`			varchar, 
	`EmailSubject`			varchar, 
	`EmailBody`			TEXT, 
	`Notes`			TEXT
);

CREATE TABLE `Invoices`
 (
	`InvoiceID`			INTEGER, 
	`InvoiceNo`			varchar, 
	`ProjectID`			INTEGER, 
	`InvoiceDate`			DateTime, 
	`DueDate`			DateTime, 
	`Amount`			REAL, 
	`Status`			varchar, 
	`Description`			TEXT, 
	`SentDate`			DateTime, 
	`Notes`			TEXT, 
	`VoidDate`			DateTime, 
	`VoidReason`			varchar, 
	`VoidedByUserID`			INTEGER, 
	`VoidPreviousStatus`			varchar
);

CREATE TABLE `InvoiceSequences`
 (
	`SequenceYear`			INTEGER, 
	`LastNumber`			INTEGER
);

CREATE TABLE `PaymentMethods`
 (
	`PaymentMethodID`			INTEGER, 
	`MethodName`			varchar, 
	`IsActive`			INTEGER, 
	`SortOrder`			INTEGER
);

CREATE TABLE `Payments`
 (
	`PaymentID`			INTEGER, 
	`InvoiceID`			INTEGER, 
	`PaymentDate`			DateTime, 
	`Amount`			REAL, 
	`Method`			varchar, 
	`ReferenceNo`			varchar, 
	`Notes`			TEXT
);

CREATE TABLE `Permissions`
 (
	`PermissionID`			INTEGER, 
	`PermissionCode`			varchar, 
	`Area`			varchar, 
	`ActionName`			varchar, 
	`Description`			varchar, 
	`PermissionGroup`			varchar
);

CREATE TABLE `ProjectAssignments`
 (
	`ProjectAssignmentID`			INTEGER, 
	`ProjectID`			INTEGER, 
	`EmployeeID`			INTEGER, 
	`Role`			varchar, 
	`AssignmentStart`			DateTime, 
	`AssignmentEnd`			DateTime, 
	`Billable`			INTEGER, 
	`Notes`			TEXT
);

CREATE TABLE `ProjectPhases`
 (
	`ProjectPhaseID`			INTEGER, 
	`ProjectID`			INTEGER, 
	`ProjectPhaseTypeID`			INTEGER, 
	`PhaseCode`			varchar, 
	`PhaseName`			varchar, 
	`SequenceNo`			INTEGER, 
	`Status`			varchar, 
	`StartDate`			DateTime, 
	`TargetDate`			DateTime, 
	`CompletedDate`			DateTime, 
	`BudgetHours`			REAL, 
	`BudgetFee`			REAL, 
	`Notes`			TEXT, 
	`IsActive`			INTEGER, 
	`CreatedAt`			DateTime
);

CREATE TABLE `ProjectPhaseTypes`
 (
	`ProjectPhaseTypeID`			INTEGER, 
	`PhaseCode`			varchar, 
	`PhaseTypeName`			varchar, 
	`SortOrder`			INTEGER, 
	`IsActive`			INTEGER
);

CREATE TABLE `ProjectRoles`
 (
	`ProjectRoleID`			INTEGER, 
	`RoleName`			varchar, 
	`IsActive`			INTEGER, 
	`SortOrder`			INTEGER
);

CREATE TABLE `Projects`
 (
	`ProjectID`			INTEGER, 
	`ProjectNo`			varchar, 
	`ClientID`			INTEGER, 
	`ProjectName`			varchar, 
	`ProjectType`			varchar, 
	`ProjectAddress`			varchar, 
	`City`			varchar, 
	`State`			varchar, 
	`Zip`			varchar, 
	`Status`			varchar, 
	`StartDate`			DateTime, 
	`TargetDate`			DateTime, 
	`CloseDate`			DateTime, 
	`ContractAmount`			REAL, 
	`ProjectManagerID`			INTEGER, 
	`ScopeNotes`			TEXT, 
	`CreatedAt`			DateTime, 
	`BillingMethod`			varchar, 
	`RetainerRequired`			INTEGER, 
	`RetainerAmount`			REAL, 
	`RetainerNotes`			TEXT
);

CREATE TABLE `Proposals`
 (
	`ProposalID`			INTEGER, 
	`ProposalNo`			varchar, 
	`ClientID`			INTEGER, 
	`ProjectID`			INTEGER, 
	`ProposalDate`			DateTime, 
	`ValidUntil`			DateTime, 
	`Fee`			REAL, 
	`Status`			varchar, 
	`Scope`			TEXT, 
	`Notes`			TEXT, 
	`ProjectSummary`			varchar, 
	`ProjectLocationText`			varchar, 
	`ProjectDescription`			TEXT, 
	`PropertyOwnerName`			varchar, 
	`DesignCompanyName`			varchar, 
	`IssueDate`			DateTime, 
	`SentDate`			DateTime, 
	`SentBy`			varchar, 
	`AcceptedDate`			DateTime, 
	`AcceptedBy`			varchar, 
	`AcceptanceNote`			TEXT, 
	`RejectedDate`			DateTime, 
	`RejectedBy`			varchar, 
	`RejectedReason`			TEXT, 
	`ExpiredDate`			DateTime, 
	`ClosedDate`			DateTime, 
	`ClosedBy`			varchar, 
	`ClosedReason`			TEXT
);

CREATE TABLE `QAReviewHistory`
 (
	`QAReviewHistoryID`			INTEGER, 
	`QAReviewID`			INTEGER, 
	`QAReviewItemID`			INTEGER, 
	`ActionType`			varchar, 
	`FromStatus`			varchar, 
	`ToStatus`			varchar, 
	`ActionByUserID`			INTEGER, 
	`ActionByEmployeeID`			INTEGER, 
	`ActionDate`			DateTime, 
	`Notes`			TEXT
);

CREATE TABLE `QAReviewItems`
 (
	`QAReviewItemID`			INTEGER, 
	`QAReviewID`			INTEGER, 
	`ItemNo`			INTEGER, 
	`Category`			varchar, 
	`Priority`			varchar, 
	`Status`			varchar, 
	`AssignedEmployeeID`			INTEGER, 
	`DueDate`			DateTime, 
	`Finding`			TEXT, 
	`Resolution`			TEXT, 
	`ResolvedByEmployeeID`			INTEGER, 
	`ResolvedDate`			DateTime, 
	`VerifiedByEmployeeID`			INTEGER, 
	`VerifiedDate`			DateTime, 
	`CreatedByUserID`			INTEGER, 
	`CreatedAt`			DateTime, 
	`UpdatedByUserID`			INTEGER, 
	`UpdatedAt`			DateTime
);

CREATE TABLE `QAReviews`
 (
	`QAReviewID`			INTEGER, 
	`ReviewNo`			varchar, 
	`ProjectID`			INTEGER, 
	`ProjectPhaseID`			INTEGER, 
	`QAReviewTypeID`			INTEGER, 
	`ReviewTitle`			varchar, 
	`PackageReference`			varchar, 
	`RevisionReference`			varchar, 
	`Status`			varchar, 
	`PreparedByEmployeeID`			INTEGER, 
	`ReviewerEmployeeID`			INTEGER, 
	`ApproverEmployeeID`			INTEGER, 
	`DueDate`			DateTime, 
	`SubmittedDate`			DateTime, 
	`ReviewCompletedDate`			DateTime, 
	`ApprovedDate`			DateTime, 
	`ScopeNotes`			TEXT, 
	`Notes`			TEXT, 
	`CreatedByUserID`			INTEGER, 
	`CreatedAt`			DateTime, 
	`UpdatedByUserID`			INTEGER, 
	`UpdatedAt`			DateTime
);

CREATE TABLE `QAReviewTypes`
 (
	`QAReviewTypeID`			INTEGER, 
	`ReviewTypeCode`			varchar, 
	`ReviewTypeName`			varchar, 
	`SortOrder`			INTEGER, 
	`IsActive`			INTEGER
);

CREATE TABLE `RolePermissions`
 (
	`RolePermissionID`			INTEGER, 
	`RoleID`			INTEGER, 
	`PermissionID`			INTEGER, 
	`Allowed`			INTEGER
);

CREATE TABLE `Roles`
 (
	`RoleID`			INTEGER, 
	`RoleName`			varchar, 
	`Description`			varchar
);

CREATE TABLE `Settings`
 (
	`SettingName`			varchar, 
	`SettingValue`			TEXT
);

CREATE TABLE `Tasks`
 (
	`TaskID`			INTEGER, 
	`ProjectID`			INTEGER, 
	`AssignedEmployeeID`			INTEGER, 
	`TaskName`			varchar, 
	`Status`			varchar, 
	`Priority`			varchar, 
	`DueDate`			DateTime, 
	`CompletedDate`			DateTime, 
	`Notes`			TEXT, 
	`ProjectPhaseID`			INTEGER, 
	`AdditionalServiceID`			INTEGER
);

CREATE TABLE `TaskTypes`
 (
	`TaskTypeID`			INTEGER, 
	`TaskTypeName`			varchar, 
	`IsActive`			INTEGER, 
	`SortOrder`			INTEGER
);

CREATE TABLE `TimeApprovalAudit`
 (
	`TimeApprovalAuditID`			INTEGER, 
	`TimeEntryID`			INTEGER, 
	`ActionType`			varchar, 
	`ActionDate`			DateTime, 
	`ActionByUserID`			INTEGER, 
	`ActionByEmployeeID`			INTEGER, 
	`PreviousStatus`			varchar, 
	`NewStatus`			varchar, 
	`Notes`			TEXT
);

CREATE TABLE `TimeEntries`
 (
	`TimeEntryID`			INTEGER, 
	`EmployeeID`			INTEGER, 
	`ProjectID`			INTEGER, 
	`WorkDate`			DateTime, 
	`Hours`			REAL, 
	`Activity`			varchar, 
	`Billable`			INTEGER, 
	`BillingRate`			REAL, 
	`Notes`			TEXT, 
	`Approved`			INTEGER, 
	`TaskID`			INTEGER, 
	`ApprovalRequired`			INTEGER, 
	`ApprovedByEmployeeID`			INTEGER, 
	`ApprovalDate`			DateTime, 
	`ApprovalStatus`			varchar, 
	`ApprovalNotes`			TEXT, 
	`SubmittedDate`			DateTime, 
	`BillingReviewed`			INTEGER, 
	`BillingReviewedByUserID`			INTEGER, 
	`BillingReviewDate`			DateTime
);

CREATE TABLE `UserPasswordAudit`
 (
	`PasswordAuditID`			INTEGER, 
	`UserID`			INTEGER, 
	`ActionType`			varchar, 
	`ActionDate`			DateTime, 
	`ActionByUserID`			INTEGER, 
	`Notes`			varchar
);

CREATE TABLE `Users`
 (
	`UserID`			INTEGER, 
	`EmployeeID`			INTEGER, 
	`UserName`			varchar, 
	`PasswordHash`			varchar, 
	`Role`			varchar, 
	`IsActive`			INTEGER, 
	`PasswordSalt`			varchar, 
	`ForcePasswordChange`			INTEGER, 
	`PasswordChangedDate`			DateTime
);

CREATE TABLE `CRCBackendInfo`
 (
	`MetaKey`			varchar, 
	`MetaValue`			TEXT
);

CREATE TABLE `ProjectDocuments`
 (
	`DocumentID`			INTEGER, 
	`ProjectID`			INTEGER, 
	`DocumentNo`			varchar, 
	`Category`			varchar, 
	`Title`			varchar, 
	`Revision`			varchar, 
	`DocumentDate`			DateTime, 
	`FileName`			varchar, 
	`FilePath`			TEXT, 
	`Status`			varchar, 
	`Notes`			TEXT, 
	`FileSizeBytes`			REAL, 
	`FileModifiedAt`			DateTime, 
	`AddedAt`			DateTime, 
	`AddedBy`			varchar, 
	`ModifiedAt`			DateTime, 
	`ModifiedBy`			varchar
);

CREATE TABLE `ProjectDocumentAudit`
 (
	`DocumentAuditID`			INTEGER, 
	`DocumentID`			INTEGER, 
	`ProjectID`			INTEGER, 
	`ActionDate`			DateTime, 
	`ActionBy`			varchar, 
	`ActionType`			varchar, 
	`Details`			TEXT
);

CREATE TABLE `ServiceAgreements`
 (
	`AgreementID`			INTEGER, 
	`AgreementNo`			varchar, 
	`ProposalID`			INTEGER, 
	`ClientID`			INTEGER, 
	`ProjectID`			INTEGER, 
	`AgreementDate`			DateTime, 
	`AgreementStatus`			varchar, 
	`TemplateVersion`			varchar, 
	`WorkingFilePath`			TEXT, 
	`SentDate`			DateTime, 
	`SignedFilePath`			TEXT, 
	`ExecutedDate`			DateTime, 
	`ProjectDocumentID`			INTEGER, 
	`HandoffStatus`			varchar, 
	`HandoffDate`			DateTime, 
	`HandoffBy`			varchar, 
	`Notes`			TEXT, 
	`CreatedAt`			DateTime, 
	`CreatedBy`			varchar, 
	`ModifiedAt`			DateTime, 
	`ModifiedBy`			varchar, 
	`AgreementType`			varchar, 
	`AgreementSourcePath`			TEXT, 
	`AgreementSourceVersion`			varchar, 
	`AgreementApprovedForClientUse`			INTEGER, 
	`AgreementApprovalDate`			DateTime, 
	`AgreementApprovedBy`			varchar, 
	`AgreementApprovalNote`			TEXT, 
	`AgreementApprovedFileSizeBytes`			REAL, 
	`AgreementApprovedFileModifiedAt`			DateTime, 
	`ProposalSnapshotID`			INTEGER, 
	`ProposalDocumentPath`			TEXT, 
	`ProposalReleaseFileSizeBytes`			REAL, 
	`ProposalReleaseFileModifiedAt`			DateTime, 
	`AgreementReleaseFileSizeBytes`			REAL, 
	`AgreementReleaseFileModifiedAt`			DateTime, 
	`ProposalProjectDocumentID`			INTEGER, 
	`WorkflowMode`			varchar, 
	`ProjectStartAuthorized`			INTEGER, 
	`ProjectStartAuthorizedAt`			DateTime, 
	`ProjectStartAuthorizedBy`			varchar, 
	`AcceptanceEvidence`			TEXT
);

CREATE TABLE `ServiceAgreementSettings`
 (
	`SettingsID`			INTEGER, 
	`TemplateStatus`			varchar, 
	`TemplateVersion`			varchar, 
	`TemplatePath`			TEXT, 
	`ApprovedForClientUse`			INTEGER, 
	`ApprovalDate`			DateTime, 
	`ApprovedBy`			varchar, 
	`ApprovalNote`			TEXT, 
	`ApprovedFileSizeBytes`			REAL, 
	`ApprovedFileModifiedAt`			DateTime, 
	`ModifiedAt`			DateTime, 
	`ModifiedBy`			varchar
);

CREATE TABLE `ServiceAgreementAudit`
 (
	`AgreementAuditID`			INTEGER, 
	`AgreementID`			INTEGER, 
	`ProposalID`			INTEGER, 
	`ProjectID`			INTEGER, 
	`ActionDate`			DateTime, 
	`ActionBy`			varchar, 
	`ActionType`			varchar, 
	`Details`			TEXT
);

CREATE TABLE `ProposalDocumentSettings`
 (
	`SettingsID`			INTEGER, 
	`TemplatePath`			TEXT, 
	`TemplateVersion`			varchar, 
	`ModifiedAt`			DateTime, 
	`ModifiedBy`			varchar
);

CREATE TABLE `ProposalDocumentSnapshots`
 (
	`ProposalSnapshotID`			INTEGER, 
	`ProposalID`			INTEGER, 
	`ClientID`			INTEGER, 
	`ProjectID`			INTEGER, 
	`ProposalNo`			varchar, 
	`ProposalStatus`			varchar, 
	`ProposalDate`			DateTime, 
	`FeeAmount`			REAL, 
	`ScopeOfServices`			TEXT, 
	`ClientDisplay`			varchar, 
	`ProjectDisplay`			varchar, 
	`TemplateVersion`			varchar, 
	`DraftDocxPath`			TEXT, 
	`FinalPdfPath`			TEXT, 
	`FileSizeBytes`			REAL, 
	`FileModifiedAt`			DateTime, 
	`GeneratedAt`			DateTime, 
	`GeneratedBy`			varchar, 
	`FinalizedAt`			DateTime, 
	`FinalizedBy`			varchar, 
	`IsCurrent`			INTEGER, 
	`SnapshotStatus`			varchar, 
	`ProjectSummary`			varchar, 
	`ProjectLocationText`			varchar, 
	`ProjectDescription`			TEXT, 
	`PropertyOwnerName`			varchar, 
	`DesignCompanyName`			varchar, 
	`IssueDate`			DateTime, 
	`ValidUntilSnapshot`			DateTime
);

CREATE TABLE `ProposalStatusAudit`
 (
	`ProposalStatusAuditID`			INTEGER, 
	`ProposalID`			INTEGER, 
	`OldStatus`			varchar, 
	`NewStatus`			varchar, 
	`ChangedAt`			DateTime, 
	`ChangedBy`			varchar, 
	`Reason`			TEXT, 
	`IsAutomatic`			INTEGER
);

CREATE TABLE `ProjectSetup`
 (
	`ProjectSetupID`			INTEGER, 
	`ProjectID`			INTEGER, 
	`SetupStatus`			varchar, 
	`TargetDateNotApplicable`			INTEGER, 
	`ProjectFolderReady`			INTEGER, 
	`SetupNotes`			TEXT, 
	`StartedAt`			DateTime, 
	`StartedByUserID`			INTEGER, 
	`CompletedAt`			DateTime, 
	`CompletedByUserID`			INTEGER, 
	`LastReviewedAt`			DateTime, 
	`LastReviewedByUserID`			INTEGER, 
	`CreatedAt`			DateTime, 
	`UpdatedAt`			DateTime, 
	`UpdatedByUserID`			INTEGER
);

CREATE TABLE `ProjectSetupAudit`
 (
	`ProjectSetupAuditID`			INTEGER, 
	`ProjectSetupID`			INTEGER, 
	`ProjectID`			INTEGER, 
	`ActionType`			varchar, 
	`FromStatus`			varchar, 
	`ToStatus`			varchar, 
	`ActionAt`			DateTime, 
	`ActionByUserID`			INTEGER, 
	`Notes`			TEXT
);

CREATE TABLE `ProjectPartyRoles`
 (
	`ProjectPartyRoleID`			INTEGER, 
	`RoleCode`			varchar, 
	`RoleName`			varchar, 
	`IsActive`			INTEGER, 
	`SortOrder`			INTEGER, 
	`IsSystem`			INTEGER, 
	`CreatedAt`			DateTime
);

CREATE TABLE `ProjectParties`
 (
	`ProjectPartyID`			INTEGER, 
	`ProjectID`			INTEGER, 
	`ClientID`			INTEGER, 
	`ContactID`			INTEGER, 
	`ProjectPartyRoleID`			INTEGER, 
	`IsPrimary`			INTEGER, 
	`StartDate`			DateTime, 
	`EndDate`			DateTime, 
	`Notes`			TEXT, 
	`SourceType`			varchar, 
	`SourceID`			INTEGER, 
	`CreatedAt`			DateTime, 
	`CreatedByUserID`			INTEGER, 
	`UpdatedAt`			DateTime, 
	`UpdatedByUserID`			INTEGER
);

CREATE TABLE `ProjectPartyAudit`
 (
	`ProjectPartyAuditID`			INTEGER, 
	`ProjectPartyID`			INTEGER, 
	`ProjectID`			INTEGER, 
	`ActionType`			varchar, 
	`OldClientID`			INTEGER, 
	`NewClientID`			INTEGER, 
	`OldContactID`			INTEGER, 
	`NewContactID`			INTEGER, 
	`OldRoleID`			INTEGER, 
	`NewRoleID`			INTEGER, 
	`OldPrimary`			INTEGER, 
	`NewPrimary`			INTEGER, 
	`OldEndDate`			DateTime, 
	`NewEndDate`			DateTime, 
	`ActionAt`			DateTime, 
	`ActionByUserID`			INTEGER, 
	`Notes`			TEXT
);

CREATE TABLE `PartyNormalizationAudit`
 (
	`PartyNormalizationAuditID`			INTEGER, 
	`ActionType`			varchar, 
	`SourceTable`			varchar, 
	`SourceID`			INTEGER, 
	`TargetTable`			varchar, 
	`TargetID`			INTEGER, 
	`Detail`			TEXT, 
	`ActionAt`			DateTime, 
	`ActionByUserID`			INTEGER
);

CREATE TABLE `DocumentStorageSettings`
 (
	`StorageSettingsID`			INTEGER, 
	`ProductionRootPath`			TEXT, 
	`RestrictedRootPath`			TEXT, 
	`FolderStructureVersion`			varchar, 
	`RestrictedAclConfirmed`			INTEGER, 
	`RestrictedAclConfirmedAt`			DateTime, 
	`RestrictedAclConfirmedBy`			varchar, 
	`ModifiedAt`			DateTime, 
	`ModifiedBy`			varchar
);

CREATE TABLE `ProjectFolderRegistry`
 (
	`ProjectFolderID`			INTEGER, 
	`ProjectID`			INTEGER, 
	`ProductionFolderPath`			TEXT, 
	`RestrictedFolderPath`			TEXT, 
	`FolderStructureVersion`			varchar, 
	`ProvisionStatus`			varchar, 
	`LastValidatedAt`			DateTime, 
	`LastValidatedBy`			varchar, 
	`CreatedAt`			DateTime, 
	`CreatedBy`			varchar, 
	`ModifiedAt`			DateTime, 
	`ModifiedBy`			varchar
);

CREATE TABLE `ProjectFolderAudit`
 (
	`ProjectFolderAuditID`			INTEGER, 
	`ProjectFolderID`			INTEGER, 
	`ProjectID`			INTEGER, 
	`ActionDate`			DateTime, 
	`ActionBy`			varchar, 
	`ActionType`			varchar, 
	`Details`			TEXT, 
	`ProductionFolderPath`			TEXT, 
	`RestrictedFolderPath`			TEXT
);

CREATE TABLE `ProjectDocumentStorageMeta`
 (
	`DocumentID`			INTEGER, 
	`StorageArea`			varchar, 
	`SourceType`			varchar, 
	`SourceID`			INTEGER, 
	`SourceKey`			varchar, 
	`ClassifiedAt`			DateTime, 
	`ClassifiedBy`			varchar
);


