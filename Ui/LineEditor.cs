using System.Text;

namespace CliMessenger.Ui;

public sealed class LineEditor
{
    private readonly StringBuilder _buffer = new();

    public string Text => _buffer.ToString();
    public int Length => _buffer.Length;
    public bool IsEmpty => _buffer.Length == 0;

    public bool Append(char value)
    {
        if (char.IsControl(value))
        {
            return false;
        }

        _buffer.Append(value);
        return true;
    }

    public bool Backspace()
    {
        if (_buffer.Length == 0)
        {
            return false;
        }

        int removeCount = 1;
        if (_buffer.Length >= 2
            && char.IsLowSurrogate(_buffer[_buffer.Length - 1])
            && char.IsHighSurrogate(_buffer[_buffer.Length - 2]))
        {
            removeCount = 2;
        }

        _buffer.Length -= removeCount;
        return true;
    }

    public string Take()
    {
        string text = _buffer.ToString();
        _buffer.Clear();
        return text;
    }
}
