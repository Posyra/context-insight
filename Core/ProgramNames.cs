using System.Collections.Immutable;
using System.Text;

namespace Posyra.ContextInsight.Core;

/// <summary>
/// Recognizes literal program names in common shell and PowerShell dispatches. No expansion,
/// file lookup or execution. Dynamic commands and here-document bodies are deliberately omitted.
/// </summary>
internal static class ProgramNames
{
    public static ImmutableArray<string> Read(string command)
    {
        var names = ImmutableArray.CreateBuilder<string>();
        var word = new StringBuilder();
        Queue<string>? hereDocs = null;
        var needProgram = true;
        var skipArgument = false;
        var redirect = false;
        var delimiter = false;
        var stopAtLine = false;
        string? wrapper = null;
        var pos = 0;
        while (pos < command.Length)
        {
            var ch = command[pos];
            if (ch is '\n' or ';' or '|' or '&' or '(' or ')' or '{' or '}')
            {
                pos++;
                if (ch == '\n')
                {
                    if (stopAtLine) break;
                    while (hereDocs?.TryDequeue(out var tag) == true) SkipBody(tag);
                }
                needProgram = true;
                redirect = delimiter = skipArgument = false;
                wrapper = null;
                continue;
            }
            if (char.IsWhiteSpace(ch)) { pos++; continue; }
            if (ch == '#')
            {
                while (pos < command.Length && command[pos] != '\n') pos++;
                continue;
            }
            if (ch is '>' or '<')
            {
                pos++;
                var doubled = pos < command.Length && command[pos] == ch;
                if (doubled) pos++;
                delimiter = ch == '<' && doubled && !Take('<');
                if (delimiter) Take('-');
                else Take('&');
                redirect = true;
                continue;
            }

            word.Clear();
            var quote = '\0';
            var dynamicWord = false;
            while (pos < command.Length)
            {
                ch = command[pos];
                if (quote == '\0' && (char.IsWhiteSpace(ch) || ch is ';' or '|' or '&' or '<' or '>' or '(' or ')' or '{' or '}')) break;
                pos++;
                if (quote != '\0' && ch == quote) { quote = '\0'; continue; }
                if (quote == '\0' && ch is '\'' or '"') { quote = ch; continue; }
                if (quote != '\'' && ch == '\\' && pos < command.Length && command[pos] is ' ' or '\n' or '\'' or '"' or ';' or '&' or '|')
                {
                    ch = command[pos++];
                    if (ch == '\n') continue;
                }
                else if (quote != '\'' && ch == '$' && pos < command.Length && command[pos] == '(')
                {
                    dynamicWord = true;
                    SkipExpansion();
                    continue;
                }
                else if (quote != '\'' && ch == '`')
                {
                    if (Take('\n')) continue;
                    dynamicWord = true;
                    var end = command.IndexOf('`', pos);
                    if (end >= 0) pos = end + 1;
                    continue;
                }
                if ((needProgram || delimiter) && word.Length <= 512) word.Append(ch);
            }
            if (delimiter)
            {
                if (word.Length is 0 or > 512 || dynamicWord) stopAtLine = true;
                else (hereDocs ??= new()).Enqueue(word.ToString());
                redirect = delimiter = false;
                continue;
            }
            if (redirect || skipArgument) { redirect = skipArgument = false; continue; }
            if (!needProgram || word.Length == 0) continue;
            var token = word.ToString();
            if (pos < command.Length && command[pos] is '>' or '<' && token.All(char.IsAsciiDigit)) continue;
            if (IsAssignment(token)) continue;
            if (token is "env" or "sudo" or "time" or "nohup" or "exec" or "command") { wrapper = token; continue; }
            if (wrapper is not null && token[0] == '-')
            {
                skipArgument = (wrapper, token) is ("env", "-u" or "-C" or "--unset" or "--chdir") or
                    ("sudo", "-u" or "-g" or "-h" or "-D" or "--user" or "--group" or "--chdir");
                continue;
            }
            if (token is "then" or "do" or "else" or "if" or "while" or "elif" or "until" or "!") continue;
            needProgram = false;
            if (dynamicWord || quote != '\0' || token.Length > 512 || token is "for" or "fi" or "done" or "esac" or "case" or "in" or "end" or "function") continue;
            var leaf = token[(token.LastIndexOfAny(['/', '\\']) + 1)..];
            if (leaf.Length is 0 or > 64 || leaf[0] is '-' or '.' || !leaf.All(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '.' or '+')) continue;
            names.Add(leaf);
        }
        return names.ToImmutable();

        bool Take(char expected)
        {
            if (pos >= command.Length || command[pos] != expected) return false;
            pos++;
            return true;
        }

        void SkipBody(string tag)
        {
            while (pos < command.Length)
            {
                var start = pos;
                while (pos < command.Length && command[pos] != '\n') pos++;
                var line = command.AsSpan(start, pos - start).TrimStart('\t').TrimEnd('\r');
                Take('\n');
                if (line.SequenceEqual(tag)) break;
            }
        }

        void SkipExpansion()
        {
            var depth = 0;
            do
            {
                var c = command[pos++];
                if (c == '(') depth++;
                else if (c == ')') depth--;
            } while (depth > 0 && pos < command.Length);
        }
    }

    private static bool IsAssignment(string token)
    {
        var end = token.IndexOf('=');
        return end > 0 && (char.IsAsciiLetter(token[0]) || token[0] == '_') &&
            token.AsSpan(0, end).IndexOfAnyExcept("0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz_") < 0;
    }
}
