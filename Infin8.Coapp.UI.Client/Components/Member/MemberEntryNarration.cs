using Infin8.Coapp.Dto;
using Infin8.Coapp.Utility;

namespace Infin8.Coapp.UI.Client.Components.Member;

/// <summary>
/// The narration of the entry being made on Member Transactions, before it is initiated (specs/ecs-extension/45 §4).
/// One instance is cascaded to the account components, which send <see cref="Edited"/> with their staging line.
/// </summary>
public sealed class MemberEntryNarration
{
    public string Default { get; private set; } = "";

    /// <summary>The Maker's text; null while it is the default, so that the line posts exactly as before.</summary>
    public string? Edited { get; private set; }

    public string Text
    {
        get => Edited ?? Default;
        set
        {
            var text = value?.Trim();
            Edited = string.IsNullOrEmpty(text) || text == Default ? null : text;
        }
    }

    public void SetMember(MemberDetailsVM member)
    {
        Default = new MemberVoucherNarration(member.MemberNo, member.PerNo, member.MemberName).Format();
        Edited = null;
    }

    public void Reset() => Edited = null;
}
