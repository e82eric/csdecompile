using System.Threading.Tasks;

namespace CsDecompileLib;

// The request was made on a namespace, which the command has no answer for (usages and
// implementations are only looked up for types and members).
class NamespaceNotSupportedCommand<T> : INavigationCommand<T>
{
    private readonly string _namespace;

    public NamespaceNotSupportedCommand(string @namespace)
    {
        _namespace = @namespace;
    }

    public Task<ResponsePacket<T>> Execute()
    {
        var response = new ResponsePacket<T>()
        {
            Message = $"NAMESPACE_NOT_SUPPORTED {_namespace}",
            Success = false
        };
        return Task.FromResult(response);
    }
}
