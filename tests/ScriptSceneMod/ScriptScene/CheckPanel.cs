using Godot;

namespace ScriptScene;

public partial class CheckPanel : Control
{
    [Export]
    public int Marker { get; set; }

    public bool ReadyCalled { get; private set; }

    public override void _Ready() => ReadyCalled = true;
}
