using System.Text.Json;

namespace PCDeck;

internal sealed class RemotePointer(
    Func<int, int, uint, uint, bool> send,
    Func<ushort[]?> pressShift,
    Action<ushort[]> releaseShift)
{
    private const uint Move = 0x0001, Wheel = 0x0800, HorizontalWheel = 0x1000;
    private readonly Func<int, int, uint, uint, bool> sendMouse = send;
    private readonly Func<ushort[]?> holdShift = pressShift;
    private readonly Action<ushort[]> liftShift = releaseShift;
    private readonly object gate = new();
    private readonly Dictionary<uint, int> pressed = new();

    public Session CreateSession() => new(this);

    public sealed class Session(RemotePointer owner)
    {
        private uint buttonDown;
        private ushort[]? shift;
        private bool closed;
        private long lastInput;

        public string? Handle(JsonElement payload)
        {
            if (payload.ValueKind != JsonValueKind.Object) return "INVALID_POINTER";
            var kind = ReadString(payload, "kind");
            lock (owner.gate)
            {
                if (closed) return "CONNECTION_CLOSED";
                lastInput = Environment.TickCount64;
                switch (kind)
                {
                    case "move":
                        if (!ReadInt(payload, "x", 512, out int x) || !ReadInt(payload, "y", 512, out int y))
                            return "INVALID_POINTER";
                        return x == 0 && y == 0 || owner.sendMouse(x, y, 0, Move) ? null : "POINTER_FAILED";
                    case "scroll":
                        if (!ReadInt(payload, "x", 240, out int horizontal) || !ReadInt(payload, "y", 240, out int vertical))
                            return "INVALID_POINTER";
                        bool result = vertical == 0 || owner.sendMouse(0, 0, unchecked((uint)vertical), Wheel);
                        if (horizontal != 0) result = owner.sendMouse(0, 0, unchecked((uint)horizontal), HorizontalWheel) && result;
                        return result ? null : "POINTER_FAILED";
                    case "click":
                        return Click(ReadButton(payload));
                    case "down":
                        return Press(ReadButton(payload), payload.TryGetProperty("shift", out var modifier) &&
                            modifier.ValueKind == JsonValueKind.True);
                    case "up":
                        return Release();
                    case "keep":
                        return null;
                    default:
                        return "INVALID_POINTER";
                }
            }
        }

        public void ReleaseIfIdle()
        {
            lock (owner.gate)
                if (buttonDown != 0 && Environment.TickCount64 - lastInput > 3_000) Release();
        }

        public void Close()
        {
            lock (owner.gate)
            {
                closed = true;
                Release();
            }
        }

        private string? Click(uint button)
        {
            if (button == 0) return "INVALID_POINTER";
            if (buttonDown != 0 || owner.pressed.ContainsKey(button)) return "POINTER_BUSY";
            if (!owner.sendMouse(0, 0, 0, button)) return "POINTER_FAILED";
            buttonDown = button;
            owner.pressed.Add(button, 1);
            return Release();
        }

        private string? Press(uint button, bool modifier)
        {
            if (button == 0 || (modifier && button != 0x0020)) return "INVALID_POINTER";
            if (buttonDown == button && modifier == (shift is not null)) return null;
            Release();
            if (modifier)
            {
                shift = owner.holdShift();
                if (shift is null) return "POINTER_FAILED";
            }
            int held = owner.pressed.GetValueOrDefault(button);
            if (held == 0 && !owner.sendMouse(0, 0, 0, button))
            {
                if (shift is { } keys) owner.liftShift(keys);
                shift = null;
                return "POINTER_FAILED";
            }
            buttonDown = button;
            owner.pressed[button] = held + 1;
            return null;
        }

        private string? Release()
        {
            bool success = true;
            if (buttonDown != 0)
            {
                int count = owner.pressed[buttonDown] - 1;
                if (count > 0) owner.pressed[buttonDown] = count;
                else
                {
                    owner.pressed.Remove(buttonDown);
                    success = owner.sendMouse(0, 0, 0, buttonDown << 1);
                }
                buttonDown = 0;
            }
            if (shift is { } keys) owner.liftShift(keys);
            shift = null;
            return success ? null : "POINTER_FAILED";
        }

        private static uint ReadButton(JsonElement payload) => ReadString(payload, "button") switch
        {
            "left" => 0x0002, "right" => 0x0008, "middle" => 0x0020, _ => 0
        };

        private static string? ReadString(JsonElement payload, string name) =>
            payload.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

        private static bool ReadInt(JsonElement payload, string name, int limit, out int result)
        {
            result = 0;
            return payload.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number &&
                value.TryGetInt32(out result) && result >= -limit && result <= limit;
        }
    }
}
