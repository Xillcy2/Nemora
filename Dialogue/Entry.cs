// Copied from Dialogue Unframed by sync-dialogue.py. Change it there.
#nullable disable
using System;
using Meitou.Game.Rendering.Frame;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Dialogue;

namespace DialogueUnframed;

internal static class Built
{
    internal static void Start(ModContext context, DialogueSettings settings)
    {
        try
        {
            var overlay = new DialogueOverlay(context, typeof(WorldCamera).Assembly, settings);
            context.AddSystem("face-each-other", build => new FaceEachOther(build.Find<DialogueSystem>(), settings), SystemAnchor.End);
            context.AddUi(new Moments.Keys());
            settings.Status = "Ready";
            context.Log("Built-in Dialogue Unframed 2.4.0 enabled for native conversations and story moments.");
        }
        catch (Exception error)
        {
            context.Harmony.UnpatchAll(context.Id);
            settings.Status = "Native window";
            context.LogError($"Dialogue Unframed compatibility check failed. Using native dialogue. {error}");
        }
    }
}

public class DialogueSettings
{
    /// <summary>The built-in copy runs. False while the separate mod is enabled: its own settings count then.</summary>
    public bool Unframed { get; internal set; }

    public string Status { get; internal set; } = "Checking";

    [Setting("Dialogue: Start with the original window", VisibleWhen = nameof(Unframed))]
    public bool Native { get; set; }

    [Setting("Dialogue: Turn to face each other when dialogue opens", VisibleWhen = nameof(Unframed), Hint = "The person you talk to and your character turn to face each other before the conversation starts.")]
    public bool FaceEachOther { get; set; } = true;

    [Setting("Dialogue: Center dialogue near the bottom", VisibleWhen = nameof(Unframed), Hint = "Turn this off to use a side column.")]
    public bool Center { get; set; } = true;

    [Setting("Dialogue: Place dialogue on the left", VisibleWhen = nameof(Unframed), Hint = "Use the left side instead of the center or right.")]
    public bool Left { get; set; }

    [Setting("Dialogue: Speech size (%)", VisibleWhen = nameof(Unframed), Min = 75, Max = 160)]
    public int Speech { get; set; } = 100;

    [Setting("Dialogue: Reply size (%)", VisibleWhen = nameof(Unframed), Min = 75, Max = 160)]
    public int Replies { get; set; } = 100;

    [Setting("Dialogue: Column width (%)", VisibleWhen = nameof(Unframed), Min = 22, Max = 65)]
    public int Width { get; set; } = 46;

    [Setting("Dialogue: Translucent text backing", VisibleWhen = nameof(Unframed))]
    public bool Backing { get; set; }

    [Setting("Dialogue: Soft-edged dialogue backing", VisibleWhen = nameof(Unframed), Hint = "Add a dark backing that fades out around the speech and replies.")]
    public bool SoftBacking { get; set; } = true;

    [Setting("Dialogue: Prioritize dialogue over game text", VisibleWhen = nameof(Unframed), Hint = "Keep the conversation above the HUD and hide non-interactive captions that overlap it.")]
    public bool DialoguePriority { get; set; } = true;

    [Setting("Dialogue: Frame the speaker when dialogue opens", VisibleWhen = nameof(Unframed), Hint = "Move and zoom the camera once to show the speaker from head to feet.")]
    public bool AutoFrame { get; set; } = true;

    public bool StoryMoments { get; set; } = true;

    [Setting("Dialogue: Enable speaker camera shortcut", VisibleWhen = nameof(Unframed), Hint = "Press F8 during a conversation to frame the current speaker again.")]
    public bool Camera { get; set; }
}
