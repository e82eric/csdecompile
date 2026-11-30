using System.Threading.Tasks;

namespace CsDecompileLib;

public class NoOpCommand<T> : INavigationCommand<T> where T: LocationsResponse, new()
{
    // Succeeds with no locations, like a search that finds nothing. The answer has a body, as the
    // answer of every other command that succeeds: it gets combined with the answers of others.
    public Task<ResponsePacket<T>> Execute()
    {
        var response = ResponsePacket.Ok(new T());
        return Task.FromResult(response);
    }
}