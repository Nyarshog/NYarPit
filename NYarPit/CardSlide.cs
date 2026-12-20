using System;
using System.Numerics;

namespace NYarPit;

// Where a row of title cards stands, and what the mouse does with it: drag the cards or the scrollbar, wheel, arrows, click. No game access.
// For both ways to show the row: NativeCards and TitleCards.
public sealed class CardSlide
{
    // What the mouse is over or holds. 0 and higher: the card of that character.
    public const int None = -1, Left = -2, Right = -3, Bar = -4;
    private const float DragFrom = 6f;       // pixels on a screen of 1440 high: less is a click
    private const float Speed = 14f;         // how fast it goes to its place: higher is faster
    private const float ThrowSeconds = 0.15f; // a fast drag goes on this long

    private float target, grabbedAt, grabbedPosition, speed;
    private int pressed = None;
    private bool held = true, dragging; // a button still held does not count as a click on new cards
    private long last;

    // The character on the left; between two while it slides.
    public float Position { get; private set; }
    public int Over { get; private set; } = None;

    public void Reset() => (Position, target, speed, pressed, held, dragging, last, Over) = (0f, 0f, 0f, None, true, false, 0, None);

    // The cards come back at the same place.
    public void LetGo() => (pressed, held, dragging, Over) = (None, true, false, None);

    // The character whose card was clicked, or None. free: the mouse is ours, no other window is under it.
    public int Update(TitleCards.Row row, int characters, Vector2 mouse, bool free, bool down, float wheel)
    {
        var now = Environment.TickCount64;
        var seconds = last == 0 ? 0f : Math.Clamp((now - last) / 1000f, 0f, 0.1f);
        last = now;
        var most = Math.Max(0, characters - row.Count);
        target = Math.Clamp(target, 0f, most);
        Position = Math.Clamp(Position, 0f, most);

        var clicked = None;
        var under = free ? Under(row, characters, mouse) : None;
        if (down && !held)
        {
            (pressed, dragging, speed) = (under, under == Bar, 0f);
            if (pressed == Bar)
            {
                // Beside the knob: its middle comes to the mouse.
                var knob = row.Knob(Position, characters);
                grabbedAt = mouse.X >= knob.Left && mouse.X < knob.Right ? mouse.X - knob.Left : knob.W / 2f;
            }
            else
                grabbedAt = mouse.X;
            if (pressed is Left or Right)
                Step(pressed == Left ? -1 : 1); // at once: not waiting for the button to come up
        }
        else if (!down && held)
        {
            if (dragging)
                target = Math.Clamp(MathF.Round(Position + speed * ThrowSeconds), 0f, most);
            else if (pressed >= 0 && pressed == under)
                clicked = pressed;
            (pressed, dragging) = (None, false);
        }
        held = down;

        if (pressed >= 0 && !dragging && most > 0 && Math.Abs(mouse.X - grabbedAt) > DragFrom * row.K)
            (dragging, grabbedAt, grabbedPosition) = (true, mouse.X, Position);
        if (dragging)
        {
            var before = Position;
            var room = pressed == Bar ? row.Bar.W - row.Knob(0f, characters).W : row.Step;
            Position = target = Math.Clamp(pressed == Bar ? (mouse.X - grabbedAt - row.Bar.Left) / Math.Max(1f, room) * most : grabbedPosition - (mouse.X - grabbedAt) / room, 0f, most);
            if (seconds > 0f)
                speed = speed * 0.7f + (pressed == Bar ? 0f : (Position - before) / seconds) * 0.3f;
        }
        else
        {
            if (wheel != 0f && free && row.Contains(mouse))
                Step(wheel > 0f ? -1 : 1);
            Position += (target - Position) * (1f - MathF.Exp(-Speed * seconds));
            if (Math.Abs(target - Position) < 0.003f)
                Position = target;
        }
        Over = dragging ? pressed == Bar ? Bar : None : under;
        return clicked;

        void Step(int by) => target = Math.Clamp(MathF.Round(target) + by, 0f, most);
    }

    // Whether the arrow on this side has something to show. by: -1 left, 1 right.
    public bool Can(int by, TitleCards.Row row, int characters) => by < 0 ? target > 0f : target < characters - row.Count;

    // For the log.
    public override string ToString() => $"over {Over}, pressed {pressed}{(dragging ? ", dragging" : "")}, position {Position:0.00}, going to {target:0.00}";

    // The mouse is on something to click or drag.
    public bool IsBusy => Over != None || dragging;

    private int Under(TitleCards.Row row, int characters, Vector2 mouse)
    {
        if (characters > row.Count)
        {
            if (Inside(row.Arrow(-1), mouse))
                return Can(-1, row, characters) ? Left : None;
            if (Inside(row.Arrow(1), mouse))
                return Can(1, row, characters) ? Right : None;
            if (Inside(row.Bar, mouse))
                return Bar;
        }
        if (!Inside(row.View, mouse))
            return None;
        for (var i = (int)Position; i < characters && i <= (int)Position + row.Count; i++)
            if (Inside(row.CardOf(i, Position), mouse))
                return i;
        return None;
    }

    private static bool Inside(PixelBox box, Vector2 at) => at.X >= box.Left && at.X < box.Right && at.Y >= box.Top && at.Y < box.Bottom;
}
