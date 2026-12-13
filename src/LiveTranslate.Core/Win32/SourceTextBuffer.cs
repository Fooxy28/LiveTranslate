namespace LiveTranslate.Core.Win32;

/// <summary>
/// Text-editing state machine for the no-focus Translate Bar (Ctrl+A selection, newlines, caret navigation).
/// </summary>
public sealed class SourceTextBuffer
{
    public string Text { get; private set; } = string.Empty;
    public int CaretIndex { get; private set; }
    public bool IsAllSelected { get; private set; }

    public bool InsertText(string input)
    {
        if (string.IsNullOrEmpty(input))
            return false;

        if (IsAllSelected)
        {
            Text = input;
            CaretIndex = Text.Length;
            IsAllSelected = false;
            return true;
        }

        Text = Text.Insert(CaretIndex, input);
        CaretIndex += input.Length;
        return true;
    }

    public bool InsertNewLine() => InsertText("\n");

    public bool SelectAll()
    {
        if (Text.Length == 0)
        {
            IsAllSelected = false;
            return false;
        }

        IsAllSelected = true;
        CaretIndex = Text.Length;
        return false;
    }

    public bool Backspace(bool ctrlHeld)
    {
        if (IsAllSelected)
        {
            Clear();
            return true;
        }

        if (CaretIndex <= 0 || Text.Length == 0)
            return false;

        if (ctrlHeld)
        {
            int idx = CaretIndex;
            while (idx > 0 && (Text[idx - 1] == ' ' || Text[idx - 1] == '\t')) idx--;
            while (idx > 0 && Text[idx - 1] != ' ' && Text[idx - 1] != '\t' && Text[idx - 1] != '\n') idx--;
            if (idx == CaretIndex && idx > 0) idx--;
            Text = Text.Remove(idx, CaretIndex - idx);
            CaretIndex = idx;
            return true;
        }

        Text = Text.Remove(CaretIndex - 1, 1);
        CaretIndex--;
        return true;
    }

    public bool Delete(bool ctrlHeld)
    {
        if (IsAllSelected)
        {
            Clear();
            return true;
        }

        if (CaretIndex >= Text.Length)
            return false;

        if (ctrlHeld)
        {
            int idx = CaretIndex;
            while (idx < Text.Length && (Text[idx] == ' ' || Text[idx] == '\t')) idx++;
            while (idx < Text.Length && Text[idx] != ' ' && Text[idx] != '\t' && Text[idx] != '\n') idx++;
            if (idx == CaretIndex && idx < Text.Length) idx++;
            Text = Text.Remove(CaretIndex, idx - CaretIndex);
            return true;
        }

        Text = Text.Remove(CaretIndex, 1);
        return true;
    }

    public void MoveLeft()
    {
        if (IsAllSelected)
        {
            IsAllSelected = false;
            CaretIndex = 0;
            return;
        }

        if (CaretIndex > 0)
            CaretIndex--;
    }

    public void MoveRight()
    {
        if (IsAllSelected)
        {
            IsAllSelected = false;
            CaretIndex = Text.Length;
            return;
        }

        if (CaretIndex < Text.Length)
            CaretIndex++;
    }

    public void MoveHome()
    {
        IsAllSelected = false;
        CaretIndex = 0;
    }

    public void MoveEnd()
    {
        IsAllSelected = false;
        CaretIndex = Text.Length;
    }

    public void Clear()
    {
        Text = string.Empty;
        CaretIndex = 0;
        IsAllSelected = false;
    }
}
