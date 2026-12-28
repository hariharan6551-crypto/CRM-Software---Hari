using System.ComponentModel.DataAnnotations;

namespace CrmApp.Models;

public sealed class CampaignPageViewModel
{
 public IReadOnlyList<CampaignVenueOption> Venues {get;init;}=[];
 public IReadOnlyList<CampaignRow> Campaigns {get;init;}=[];
 public IReadOnlyList<CampaignTemplateRow> Templates {get;init;}=[];
}
public sealed record CampaignVenueOption(Guid Id,string Name);
public sealed record CampaignRow(Guid Id,string Name,string Type,string Channel,string Status,string? AudienceTier,string? Venue,DateTimeOffset? ScheduledAt,long EstimatedAudience,long DeliveryCount);
public sealed record CampaignTemplateRow(Guid Id,string Name,string Channel,string? Subject,string Body,bool IsActive);
public sealed class CampaignInput
{
 [Required,StringLength(120)] public string Name {get;set;}=string.Empty;
 [Required] public string CampaignType {get;set;}="One-Time";
 [Required] public string Channel {get;set;}="Email";
 public string? AudienceTier {get;set;}
 public Guid? VenueId {get;set;}
 [StringLength(120)] public string? SenderName {get;set;}
 [StringLength(200)] public string? SenderEmail {get;set;}
 [StringLength(160)] public string? Subject {get;set;}
 [StringLength(250)] public string? PreviewText {get;set;}
 [Required,StringLength(10000)] public string MessageBody {get;set;}=string.Empty;
}
public sealed class CampaignScheduleInput
{
 [Required] public Guid Id {get;set;}
 [Required] public DateTimeOffset ScheduledAt {get;set;}
}
public sealed class CampaignTemplateInput
{
 [Required,StringLength(120)] public string Name {get;set;}=string.Empty;
 [Required] public string Channel {get;set;}="Email";
 [StringLength(160)] public string? Subject {get;set;}
 [StringLength(250)] public string? PreviewText {get;set;}
 [Required,StringLength(10000)] public string Body {get;set;}=string.Empty;
}
