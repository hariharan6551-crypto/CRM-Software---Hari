using System.ComponentModel.DataAnnotations;

namespace CrmApp.Models;

public sealed class AssistantQuestionModel
{
    [Required, StringLength(500)]
    public string Question { get; set; } = string.Empty;

    public Guid? ConversationId { get; set; }
}
