"""Copies Dialogue Unframed's source into Dialogue/, so Nemora.dll carries the whole mod. Usage: python3 sync-dialogue.py <Dialogue Unframed source folder>"""
import re, sys
from pathlib import Path
src, out = Path(sys.argv[1]), Path(__file__).parent / 'Dialogue'
out.mkdir(exist_ok=True)
for name in ('ConversationCamera', 'DialogueOverlay', 'FaceEachOther', 'FacingMath', 'Moments', 'Entry'):
    s = (src / f'{name}.cs').read_text(encoding='utf-8-sig').replace('\r\n', '\n')
    if name == 'Entry':
        s, n = re.subn(r'public sealed class Entry : IMod', 'internal static class Built', s); assert n == 1
        s, n = re.subn(r'public void Initialize\(ModContext context\)', 'internal static void Start(ModContext context, DialogueSettings settings)', s); assert n == 1
        s, n = re.subn(r' *var settings = new DialogueSettings\(\);\n *context\.AddSettings\(settings\);\n', '', s); assert n == 1
        s = s.replace('context.Log("Dialogue Unframed ', 'context.Log("Built-in Dialogue Unframed ')
        s, n = re.subn(r'public sealed class DialogueSettings\n\{', 'public class DialogueSettings\n{\n    /// <summary>The built-in copy runs. False while the separate mod is enabled: its own settings count then.</summary>\n    public bool Unframed { get; internal set; }\n', s); assert n == 1
        s, n = re.subn(r'    \[Setting\("Story moments"[^\n]*\n', '', s); assert n == 1   # NEMORA has that switch itself
        s, n = re.subn(r'\[Setting\("([^"]+)"', r'[Setting("Dialogue: \1", VisibleWhen = nameof(Unframed)', s); assert n >= 10
    (out / f'{name}.cs').write_text('// Copied from Dialogue Unframed by sync-dialogue.py. Change it there.\n#nullable disable\n' + s)
print('copied')
