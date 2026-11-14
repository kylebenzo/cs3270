using System;
using System.Collections.Generic;
using System.Globalization;

namespace Cs3270
{
    /// <summary>
    /// The s3270 status line: 12 blank-separated fields describing the emulator state after a command.
    /// </summary>
    /// <remarks>
    /// See the "Status Line" section of the s3270 manual. When the line does not have exactly
    /// 12 fields the message is invalid and every interpreted property returns <c>null</c>.
    /// </remarks>
    public sealed class StatusMessage
    {
        private const int FieldCount = 12;

        /// <summary>Parses a raw status line.</summary>
        public StatusMessage(string status)
        {
            var fields = (status ?? string.Empty).Split(' ');
            if (fields.Length != FieldCount)
            {
                Raw = new string(' ', FieldCount);
                IsValid = false;
                Fields = Array.Empty<string>();
                return;
            }

            Raw = status!;
            IsValid = true;
            Fields = fields;
            Keyboard = fields[0];
            Screen = fields[1];
            Field = fields[2];
            Connection = fields[3];
            Emulator = fields[4];
            Model = fields[5];
            NumOfRows = fields[6];
            NumOfCols = fields[7];
            CursorRow = fields[8];
            CursorCol = fields[9];
            WinId = fields[10];
            ExecutionTime = fields[11];
        }

        /// <summary>The raw status line (12 blanks if invalid).</summary>
        public string Raw { get; }

        /// <summary>Whether the line had exactly 12 fields.</summary>
        public bool IsValid { get; }

        /// <summary>The 12 raw fields, or an empty list if invalid.</summary>
        public IReadOnlyList<string> Fields { get; }

        /// <summary>Raw field 1: keyboard state (U, L or E).</summary>
        public string? Keyboard { get; }

        /// <summary>Raw field 2: screen formatting (F or U).</summary>
        public string? Screen { get; }

        /// <summary>Raw field 3: field protection (P or U).</summary>
        public string? Field { get; }

        /// <summary>Raw field 4: connection state (<c>C(host)</c> or N).</summary>
        public string? Connection { get; }

        /// <summary>Raw field 5: emulator mode (I, L, C, P or N).</summary>
        public string? Emulator { get; }

        /// <summary>Raw field 6: model number.</summary>
        public string? Model { get; }

        /// <summary>Raw field 7: number of rows.</summary>
        public string? NumOfRows { get; }

        /// <summary>Raw field 8: number of columns.</summary>
        public string? NumOfCols { get; }

        /// <summary>Raw field 9: cursor row (0-origin).</summary>
        public string? CursorRow { get; }

        /// <summary>Raw field 10: cursor column (0-origin).</summary>
        public string? CursorCol { get; }

        /// <summary>Raw field 11: window id.</summary>
        public string? WinId { get; }

        /// <summary>Raw field 12: command execution time.</summary>
        public string? ExecutionTime { get; }

        /// <summary>
        /// <c>"Unlocked"</c>, <c>"Locked"</c> (waiting for the host or not connected),
        /// <c>"Locked because of an operator error"</c>, or <c>null</c>.
        /// </summary>
        public string? KeyboardState
        {
            get
            {
                if (!IsValid) return null;
                switch (Keyboard)
                {
                    case "U": return "Unlocked";
                    case "L": return "Locked";
                    case "E": return "Locked because of an operator error";
                    default: return null;
                }
            }
        }

        /// <summary><c>"Formatted"</c>, <c>"Unformatted"</c>, or <c>null</c>.</summary>
        public string? ScreenFormatting
        {
            get
            {
                if (!IsValid) return null;
                switch (Screen)
                {
                    case "F": return "Formatted";
                    case "U": return "Unformatted";
                    default: return null;
                }
            }
        }

        /// <summary><c>"Protected"</c>, <c>"Unprotected"</c>, <c>"Unknown"</c>, or <c>null</c> if invalid.</summary>
        public string? FieldProtection
        {
            get
            {
                if (!IsValid) return null;
                switch (Field)
                {
                    case "P": return "Protected";
                    case "U": return "Unprotected";
                    default: return "Unknown";
                }
            }
        }

        /// <summary><c>true</c> if connected, <c>false</c> if not, <c>null</c> if invalid or unknown.</summary>
        public bool? ConnectionState
        {
            get
            {
                if (!IsValid) return null;
                if (Connection!.StartsWith("C(", StringComparison.Ordinal)) return true;
                if (Connection == "N") return false;
                return null;
            }
        }

        /// <summary>
        /// <c>"3270"</c>, <c>"NVT Line"</c>, <c>"NVT Character"</c>, <c>"Unnegotiated"</c>,
        /// <c>"Not connected"</c>, or <c>null</c>.
        /// </summary>
        public string? EmulatorMode
        {
            get
            {
                if (!IsValid) return null;
                switch (Emulator)
                {
                    case "I": return "3270";
                    case "L": return "NVT Line";
                    case "C": return "NVT Character";
                    case "P": return "Unnegotiated";
                    case "N": return "Not connected";
                    default: return null;
                }
            }
        }

        /// <summary>The terminal model number (2..5), or <c>null</c> if invalid.</summary>
        public string? ModelNumber => IsValid ? Model : null;

        /// <summary>The screen size, or <c>null</c> if invalid.</summary>
        public (int Rows, int Cols)? ScreenDefinition
        {
            get
            {
                if (IsValid && TryParse(NumOfRows, out var rows) && TryParse(NumOfCols, out var cols))
                {
                    return (rows, cols);
                }

                return null;
            }
        }

        /// <summary>The cursor position, 1-origin, or <c>null</c> if invalid.</summary>
        public (int Row, int Col)? CursorPosition
        {
            get
            {
                if (IsValid && TryParse(CursorRow, out var row) && TryParse(CursorCol, out var col))
                {
                    return (row + 1, col + 1);
                }

                return null;
            }
        }

        /// <summary>
        /// The X window identifier. For s3270 this is always <c>"0x0"</c>; any other value yields <c>null</c>.
        /// </summary>
        public string? WindowId => IsValid && WinId == "0x0" ? WinId : null;

        /// <summary>
        /// The host execution time of the last command, or <c>"-"</c> if it needed no host response;
        /// <c>null</c> if invalid.
        /// </summary>
        public string? ExecTime => IsValid ? ExecutionTime : null;

        /// <inheritdoc />
        public override string ToString() => Raw;

        private static bool TryParse(string? value, out int result) =>
            int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out result);
    }
}
