using System.Text;
using FFXIVClientStructs.FFXIV.Client.System.String;
using FFXIVClientStructs.FFXIV.Client.UI;

namespace WeiyueSearch.Services;

/// <summary>Sends a single client command through the same entry point as the chat box.</summary>
internal static unsafe class ChatCommandSender
{
    private const AllowedEntities AllowedChatEntities = (AllowedEntities)0x27F;

    public static void SendCommand(string command)
    {
        if (string.IsNullOrWhiteSpace(command) || command[0] != '/')
            throw new ArgumentException("Command must start with a slash.", nameof(command));
        if (command.Length != Sanitize(command).Length)
            throw new ArgumentException("Command contains characters rejected by the chat box.", nameof(command));
        if (Encoding.UTF8.GetByteCount(command) > 500)
            throw new ArgumentException("Command exceeds the chat box limit of 500 UTF-8 bytes.", nameof(command));

        var message = Utf8String.FromString(command);
        if (message == null)
            throw new InvalidOperationException("Could not allocate a chat message.");

        try
        {
            UIModule.Instance()->ProcessChatBoxEntry(message);
        }
        finally
        {
            message->Dtor(true);
        }
    }

    private static string Sanitize(string text)
    {
        var value = Utf8String.FromString(text);
        if (value == null)
            return string.Empty;
        try
        {
            value->SanitizeString(AllowedChatEntities);
            return value->ToString();
        }
        finally
        {
            value->Dtor(true);
        }
    }
}
