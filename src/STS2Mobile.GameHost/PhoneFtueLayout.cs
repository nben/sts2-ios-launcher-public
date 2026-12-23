using System;
using Godot;

namespace STS2Mobile.GameHost;

internal sealed class PhoneFtueLayout
{
    private (ulong Id, Vector2 Scale, Vector2 Pivot) _ascension;
    private ulong _rewardId, _arrowId;
    private ulong _barId, _treasureId, _lootId;
    private float _rotation;

    public void Track(Node node)
    {
        switch (node.GetType().FullName)
        {
            case PortraitBetweenLayout.CardRewardTypeName: _rewardId = node.GetInstanceId(); break;
            case PortraitBetweenLayout.TreasureRelicTypeName: _treasureId = node.GetInstanceId(); break;
            case PortraitBetweenLayout.RewardsScreenTypeName: _lootId = node.GetInstanceId(); break;
            case "MegaCrit.Sts2.Core.Nodes.CommonUi.NTopBar": _barId = node.GetInstanceId(); break;
        }
    }

    public static Control? PlaceMap(Control tutorial, Rect2 safe, Func<Control, PortraitControlSnapshot> capture)
    {
        if (tutorial.GetNodeOrNull<Control>("%Header") is not { } panel ||
            tutorial.GetNodeOrNull<Control>("%Positioner") is not { } anchor ||
            tutorial.GetNodeOrNull<Control>("%FtueConfirmButton") is not { } confirm) return null;
        while (panel.GetParent() is Control parent && parent != anchor) panel = parent;
        if (panel.GetParent() != anchor || panel.Size.X < 1f || panel.Size.Y < 1f) return null;
        capture(panel);
        Rect2 area = safe.Grow(-16f);
        float scale = Math.Min(1.7f, Math.Min(area.Size.X / panel.Size.X, (area.Size.Y - 64f) / panel.Size.Y));
        if (scale <= 0f) return null;
        panel.Scale = Vector2.One * scale;
        Rect2 box = panel.GetGlobalRect().Merge(confirm.GetGlobalRect());
        Vector2 target = anchor.GlobalPosition + new Vector2(230f, -200f - box.Size.Y);
        Vector2 delta = target.Clamp(area.Position, (area.End - box.Size).Max(area.Position)) - box.Position;
        if (delta.LengthSquared() > 0.25f) panel.GlobalPosition += delta;
        // The arrow is a child of the panel. Its tip must stay over the room when the panel moves.
        if (panel.GetNodeOrNull<Control>("Arrow") is { } arrow)
        {
            capture(arrow);
            arrow.PivotOffset = arrow.Size * new Vector2(0.08f, 0.94f);
            arrow.Scale = Vector2.One / scale;
            Vector2 tip = anchor.GlobalPosition - new Vector2(0f, 60f);
            arrow.Position = panel.GetGlobalTransform().AffineInverse() * tip - arrow.PivotOffset;
        }
        return confirm;
    }

    public bool TryPlace(Control tutorial, Rect2 safe, Func<Control, PortraitControlSnapshot> capture)
    {
        if (tutorial.GetType().Name == "NCombatRulesFtue")
            return PlaceCombatRules(tutorial, safe, capture);
        if (tutorial.GetType().Name is "NAscensionSingleplayerFtue" or "NAscensionMultiplayerFtue")
            return PlaceAscension(tutorial, safe, capture);
        if (tutorial.GetType().Name is "NObtainPotionFtue" or "NRelicRewardFtue")
            return PlaceItem(tutorial, safe, capture);
        if (tutorial.GetType().Name != "NPowerCardFtue" || _rewardId == 0 ||
            GodotObject.InstanceFromId(_rewardId) is not Control screen || !screen.IsVisibleInTree() ||
            screen.GetNodeOrNull<Control>("UI/CardRow") is not { } row ||
            tutorial.GetNodeOrNull<Control>("FtuePopup") is not { } popup || popup.Size.X < 1f || popup.Size.Y < 1f) return false;

        // The tutorial raises the first Power above the dimmer. A holder has no size of its own.
        foreach (Node child in row.GetChildren())
        {
            if (child is not Control { ZIndex: > 0 } holder || holder.IsQueuedForDeletion() ||
                holder.GetNodeOrNull<Control>("%Hitbox") is not { } hitbox) continue;
            Rect2 card = hitbox.GetGlobalRect();
            if (!card.HasArea()) continue;
            capture(popup);
            popup.PivotOffset = Vector2.Zero;
            Vector2 point, position;
            float angle, scale;
            if (safe.Size.Y > safe.Size.X)
            {
                scale = Math.Min(1.7f, (safe.Size.X - 32f) / popup.Size.X);
                Vector2 size = popup.Size * scale;
                bool below = card.End.Y + 192f + size.Y <= safe.End.Y - 32f;
                point = new Vector2(card.GetCenter().X, below ? card.End.Y + 12f : card.Position.Y - 12f);
                angle = below ? -MathF.PI / 2f : MathF.PI / 2f;
                float y = below ? card.End.Y + 192f : card.Position.Y - 192f - size.Y;
                position = new Vector2(safe.GetCenter().X - size.X * 0.5f, Math.Max(y, safe.Position.Y + 16f));
            }
            else
            {
                float left = card.Position.X - safe.Position.X, right = safe.End.X - card.End.X;
                scale = Math.Min(1.46f, (Math.Max(left, right) - 32f) / popup.Size.X);
                Vector2 size = popup.Size * scale;
                float y = safe.End.Y - size.Y - 32f;
                position = new Vector2(left > right ? card.Position.X - 16f - size.X : card.End.X + 16f, y);
                point = new Vector2(left > right ? card.Position.X - 12f : card.End.X + 12f, Math.Min(card.GetCenter().Y, y - 100f));
                angle = left > right ? 0f : MathF.PI;
            }
            popup.Scale = Vector2.One * scale;
            popup.GlobalPosition = position;
            if (tutorial.GetNodeOrNull<Control>("Arrow") is { } arrow)
            {
                capture(arrow);
                RememberArrow(arrow);
                // The arrow points from the upper right to the lower left of its texture.
                arrow.PivotOffset = arrow.Size * new Vector2(0.08f, 0.94f);
                arrow.Rotation = angle - 2.46f;
                arrow.Scale = Vector2.One * 0.58f;
                arrow.Position = tutorial.GetGlobalTransformWithCanvas().AffineInverse() * point - arrow.PivotOffset;
            }
            return true;
        }
        return false;
    }

    private void RememberArrow(Control arrow)
    {
        if (_arrowId == arrow.GetInstanceId()) return;
        _arrowId = arrow.GetInstanceId();
        _rotation = arrow.Rotation;
    }

    private Rect2 HighlightedItem(bool potion)
    {
        if (potion)
        {
            if (_barId != 0 && GodotObject.InstanceFromId(_barId) is Control bar &&
                bar.GetNodeOrNull<Control>("%PotionContainer/MarginContainer/PotionHolders") is { } belt && belt.IsVisibleInTree())
                return belt.GetGlobalRect();
            return default;
        }
        if (_treasureId != 0 && GodotObject.InstanceFromId(_treasureId) is Control treasure &&
            treasure.GetNodeOrNull<Control>("Container") is { } layouts && layouts.IsVisibleInTree())
        {
            Rect2 group = default;
            foreach (Node layout in layouts.GetChildren())
                if (layout is Control { Visible: true })
                    foreach (Node item in layout.GetChildren())
                        if (item is Control { Visible: true } holder)
                            group = group.HasArea() ? group.Merge(holder.GetGlobalRect()) : holder.GetGlobalRect();
            if (group.HasArea()) return group;
        }
        if (_lootId != 0 && GodotObject.InstanceFromId(_lootId) is Control loot &&
            loot.GetNodeOrNull<Control>("%RewardsContainer") is { } rows && rows.IsVisibleInTree())
            foreach (Node row in rows.GetChildren())
                if (row is Control { Visible: true, ZIndex: > 0 } reward && row.GetType().Name == "NRewardButton")
                    return reward.GetGlobalRect();
        return default;
    }

    private bool PlaceItem(Control tutorial, Rect2 safe, Func<Control, PortraitControlSnapshot> capture)
    {
        if (tutorial.GetNodeOrNull<Control>("FtuePopup") is not { } panel || panel.Size.X < 1f ||
            panel.GetNodeOrNull<Control>("FtueConfirmButton") is not { } confirm ||
            tutorial.GetNodeOrNull<Control>("Arrow") is not { } arrow) return false;
        Rect2 item = HighlightedItem(tutorial.GetType().Name == "NObtainPotionFtue").Intersection(safe);
        if (!item.HasArea()) return false;

        Rect2 area = safe.Grow(-20f);
        float above = item.Position.Y - area.Position.Y;
        float below = area.End.Y - item.End.Y;
        bool under = below >= above;
        float room = Math.Max(above, below);
        float gap = Math.Clamp(room * 0.24f, 80f, 210f);
        float scale = Math.Min(1.7f, Math.Min(area.Size.X / panel.Size.X, (room - gap) / (panel.Size.Y + 16f)));
        if (scale <= 0f) return false;

        capture(panel);
        capture(arrow);
        RememberArrow(arrow);
        panel.PivotOffset = Vector2.Zero;
        panel.Scale = Vector2.One * scale;
        float x = Math.Clamp(item.GetCenter().X - panel.Size.X * scale * 0.5f, area.Position.X,
            Math.Max(area.Position.X, area.End.X - panel.Size.X * scale));
        float y = under ? item.End.Y + gap : item.Position.Y - gap - (panel.Size.Y + 16f) * scale;
        panel.GlobalPosition = new Vector2(x, y);
        if (safe.Size.Y > safe.Size.X)
        {
            capture(confirm);
            confirm.CustomMinimumSize = new Vector2(confirm.CustomMinimumSize.X, Math.Max(75f, MathF.Ceiling(PortraitBands.MinTarget / scale)));
        }

        Vector2 tip = new(item.GetCenter().X, under ? item.End.Y + 8f : item.Position.Y - 8f);
        arrow.PivotOffset = ItemArrowTip(arrow);
        arrow.Rotation = (under ? -MathF.PI / 2f : MathF.PI / 2f) + 2.46f;
        arrow.Scale = Vector2.One * ((gap - 16f) / arrow.Size.Length());
        arrow.Position = tutorial.GetGlobalTransformWithCanvas().AffineInverse() * tip - arrow.PivotOffset;
        return true;
    }

    // These arrows use the vertically flipped texture, with the tip near its top left.
    internal static Vector2 ItemArrowTip(Control arrow) => arrow.Size * new Vector2(0.08f, 0.06f);

    private static bool PlaceCombatRules(Control tutorial, Rect2 safe, Func<Control, PortraitControlSnapshot> capture)
    {
        if (tutorial.GetNodeOrNull<Control>("Image") is not { } image ||
            tutorial.GetNodeOrNull<Control>("Description") is not { } text ||
            tutorial.GetNodeOrNull<Label>("Header") is not { } title ||
            tutorial.GetNodeOrNull<Label>("PageCount") is not { } page ||
            tutorial.GetNodeOrNull<Control>("LeftArrow") is not { } back ||
            tutorial.GetNodeOrNull<Control>("RightArrow") is not { } next) return false;

        capture(back);
        capture(next);
        PortraitControlSnapshot description = capture(text);
        capture(title);
        capture(page);
        Vector2 center = safe.GetCenter();
        float arrowY = center.Y;
        float margin = 40f;
        float captionTop = title.Position.Y;
        float width = title.Size.X * title.Scale.X;
        if (safe.Size.Y > safe.Size.X)
        {
            capture(image);
            float height = image.Size.Y + text.Size.Y;
            float scale = Math.Min(1.35f, Math.Min((safe.Size.Y - 224f) / height, (safe.Size.X - 48f) / image.Size.X));
            image.Scale = text.Scale = Vector2.One * scale;
            float top = center.Y - (height * scale + 176f) * 0.5f;
            image.Position = new Vector2(center.X - image.Size.X * scale * 0.5f, top);
            text.Position = new Vector2(center.X - text.Size.X * scale * 0.5f, top + image.Size.Y * scale + 16f);
            arrowY = top + height * scale + 112f;
            width = safe.Size.X - 2f * (margin + next.Size.X + 16f);
            captionTop = arrowY - 60f;
        }
        else
        {
            // In Full Screen the camera can take space from only one side of the lesson.
            capture(tutorial);
            tutorial.Position = new Vector2(center.X - tutorial.Size.X * 0.5f, 0f);
            float originalWidth = description.InitialOffsetRight - description.InitialOffsetLeft +
                (text.AnchorRight - text.AnchorLeft) * tutorial.Size.X;
            float gap = (safe.Size.X - image.Size.X - originalWidth - 42f) * 0.5f;
            margin = Math.Clamp((gap - next.Size.X) * 0.5f, 0f, margin);
            float room = safe.End.X - margin - next.Size.X - 16f - text.GlobalPosition.X;
            text.PivotOffset = new Vector2(0f, text.Size.Y * 0.5f);
            float scale = 32f / 28f;
            // Sliding between pages temporarily reduces the space beside the arrow.
            if (!LandscapeSafeArea.Measure(tutorial.GetWindow()).IsDesktopSized && originalWidth > 1f)
                text.Size = new Vector2(Math.Clamp(room / scale, 1f, originalWidth), text.Size.Y);
            text.Scale = Vector2.One * Math.Clamp(room / text.Size.X, 1f, scale);
        }
        PlaceCaption(title, captionTop);
        PlaceCaption(page, captionTop + 60f);
        back.GlobalPosition = new Vector2(safe.Position.X + margin, arrowY - back.Size.Y * 0.5f);
        next.GlobalPosition = new Vector2(safe.End.X - margin - next.Size.X, arrowY - next.Size.Y * 0.5f);
        return true;

        void PlaceCaption(Label label, float y)
        {
            float scale = Math.Max(1f, 32f / label.GetThemeFontSize("font_size"));
            label.CustomMinimumSize = Vector2.Zero;
            label.Size = new Vector2(width, 60f) / scale;
            label.Scale = Vector2.One * scale;
            label.Position = new Vector2((tutorial.Size.X - width) * 0.5f, y);
        }
    }

    private bool PlaceAscension(Control tutorial, Rect2 safe, Func<Control, PortraitControlSnapshot> capture)
    {
        if (tutorial.GetNodeOrNull<Control>("VerticalPopup") is not { } panel ||
            panel.GetNodeOrNull<Control>("VBoxContainer") is not { } box ||
            box.GetNodeOrNull<Control>("Disclaimer") is not { } note ||
            tutorial.GetNodeOrNull<Control>("FtueConfirmButton") is not { } confirm || panel.Size.X < 1f) return false;

        // The button is a sibling of the panel. Its focus tween owns its scale and the entrance tween owns the root position.
        if (_ascension.Id != tutorial.GetInstanceId())
            _ascension = (tutorial.GetInstanceId(), tutorial.Scale, tutorial.PivotOffset);
        capture(panel);
        capture(confirm);
        float noteBottom = box.Position.Y + note.Position.Y + note.Size.Y;
        float height = Math.Max(panel.Size.Y, noteBottom + 16f + confirm.Size.Y);
        float scale = Math.Min((safe.Size.X - 48f) / panel.Size.X, (safe.Size.Y - 20f) / height);
        Vector2 pivot = tutorial.Size * 0.5f;
        tutorial.PivotOffset = pivot;
        tutorial.Scale = Vector2.One * scale;
        Vector2 center = pivot + (safe.GetCenter() - pivot) / scale;
        panel.Position = center - new Vector2(panel.Size.X, height) * 0.5f;
        confirm.Position = center + new Vector2(-confirm.Size.X * 0.5f, height * 0.5f - confirm.Size.Y);
        return true;
    }

    public void Restore()
    {
        if (_ascension.Id != 0 && GodotObject.InstanceFromId(_ascension.Id) is Control tutorial)
        {
            tutorial.Scale = _ascension.Scale;
            tutorial.PivotOffset = _ascension.Pivot;
        }
        _ascension = default;
        if (_arrowId != 0 && GodotObject.InstanceFromId(_arrowId) is Control arrow)
            arrow.Rotation = _rotation;
        _arrowId = 0;
    }
}
