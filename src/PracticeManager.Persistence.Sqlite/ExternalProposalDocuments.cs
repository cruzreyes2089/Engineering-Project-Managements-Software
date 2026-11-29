using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using PracticeManager.Core;
namespace PracticeManager.Persistence;
public sealed record ExternalProposalDocument(long Id,long ProposalId,int Revision,string IssuedHash,string FileName,string Sha256,long Bytes,string RecordedUtc);
public sealed partial class LocalPractice
{
 // Optional exact issued PDF copy. This is evidence of the operator's
 // registration, not proof of delivery, signatures or approval.
 public ExternalProposalDocument RegisterIssuedProposalPdf(long proposal,int revision,string expectedHash,string fileName,byte[] pdf,bool confirmed)
 {
  if(!confirmed)throw new ArgumentException("Confirm that this is the externally prepared issued revision.");
  var name=Validation.Text(fileName,180,"PDF file name",true);
  if(name.Any(ch=>char.IsControl(ch)||ch is '/' or '\\' or ':' or '<' or '>' or '"' or '|' or '?' or '*')||!name.EndsWith(".pdf",StringComparison.OrdinalIgnoreCase)||pdf==null||!LooksLikePdf(pdf))throw new ArgumentException("Select a PDF no larger than 10 MiB.");
  var copy=pdf.ToArray();try
  {
   using var c=Open();using var t=c.BeginTransaction(deferred:false);RequireProposalIntakeCandidate(c,t);var actor=Require(c,t,"Engagements.Edit");Require(c,t,"Engagements.View");Require(c,t,"Clients.View");
   var snapshot=Scalar(c,t,"SELECT snapshot FROM proposals WHERE id=$p AND revision=$r AND snapshot_hash=$h AND state IN ('Issued','Accepted','Rejected')",("$p",proposal),("$r",revision),("$h",expectedHash)) as string;
   if(snapshot==null||HashProposal(snapshot)!=expectedHash)throw new ArgumentException("Current issued revision changed. Refresh.");
   var hash=AgreementHash(copy);
   var existing=Scalar(c,t,"SELECT id FROM proposal_external_pdfs WHERE proposal_id=$p AND revision=$r AND pdf_hash=$h",("$p",proposal),("$r",revision),("$h",hash));
   if(existing is long id)
   {
    var doc=ReadExternalProposalMetadata(c,t,proposal,id);
    if(doc.IssuedHash!=expectedHash||doc.FileName!=name||doc.Bytes!=copy.Length)throw new ArgumentException("PDF already registered with different metadata.");
    var original=Scalar(c,t,"SELECT pdf_bytes FROM proposal_external_pdfs WHERE id=$i",("$i",id)) as byte[];
    if(original==null||!original.SequenceEqual(copy))throw new ArgumentException("Registered PDF integrity requires review.");
    return doc;
   }
   Exec(c,t,"INSERT INTO proposal_external_pdfs(proposal_id,revision,issued_hash,file_name,pdf_hash,pdf_bytes,actor_id) VALUES($p,$r,$i,$n,$h,$b,$a)",("$p",proposal),("$r",revision),("$i",expectedHash),("$n",name),("$h",hash),("$b",copy),("$a",actor));
   var docId=Last(c,t);Audit(c,t,actor,"RegisterIssuedProposalPdf","ProposalExternalPdf",docId);var result=ReadExternalProposalMetadata(c,t,proposal,docId);t.Commit();return result;
  }
  finally{CryptographicOperations.ZeroMemory(copy);}
 }
 static ExternalProposalDocument ReadExternalProposalMetadata(SqliteConnection c,SqliteTransaction t,long proposal,long id)
 {
  using var q=Command(c,t,"SELECT id,proposal_id,revision,issued_hash,file_name,pdf_hash,length(pdf_bytes),recorded_utc FROM proposal_external_pdfs WHERE proposal_id=$p AND id=$i",("$p",proposal),("$i",id));using var rows=q.ExecuteReader();if(!rows.Read())throw new ArgumentException("Proposal PDF unavailable.");return ExternalProposalRow(rows);
 }
 static ExternalProposalDocument ExternalProposalRow(SqliteDataReader r)=>new(r.GetInt64(0),r.GetInt64(1),r.GetInt32(2),r.GetString(3),r.GetString(4),r.GetString(5),r.GetInt64(6),r.GetString(7));
 public IReadOnlyList<ExternalProposalDocument> ReadExternalProposalDocuments(long proposal)
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:true);RequireProposalIntakeCandidate(c,t);Require(c,t,"Engagements.View");Require(c,t,"Clients.View");
  using var q=Command(c,t,"SELECT id,proposal_id,revision,issued_hash,file_name,pdf_hash,length(pdf_bytes),recorded_utc FROM proposal_external_pdfs WHERE proposal_id=$p ORDER BY revision,id LIMIT 501",("$p",proposal));using var rows=q.ExecuteReader();var result=new List<ExternalProposalDocument>();while(rows.Read()){if(result.Count>=500)throw new ArgumentException("Proposal PDF history exceeds review limit.");result.Add(ExternalProposalRow(rows));}return result.AsReadOnly();
 }
 public byte[] RetrieveExternalProposalPdf(long proposal,long id,string expectedHash)
 {
  using var c=Open();using var t=c.BeginTransaction(deferred:true);RequireProposalIntakeCandidate(c,t);Require(c,t,"Engagements.View");Require(c,t,"Clients.View");Require(c,t,"Engagements.Export");
  var doc=ReadExternalProposalMetadata(c,t,proposal,id);
  if(doc.Sha256!=expectedHash)throw new ArgumentException("Proposal PDF changed. Refresh.");
  var bytes=Scalar(c,t,"SELECT pdf_bytes FROM proposal_external_pdfs WHERE id=$i AND proposal_id=$p",("$i",id),("$p",proposal)) as byte[];
  if(bytes==null||!LooksLikePdf(bytes)||bytes.LongLength!=doc.Bytes||AgreementHash(bytes)!=doc.Sha256)throw new ArgumentException("Registered PDF integrity failed.");
  return bytes;
 }
}
