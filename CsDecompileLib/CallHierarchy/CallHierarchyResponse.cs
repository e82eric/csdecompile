using System.Collections.Generic;

namespace CsDecompileLib.CallHierarchy
{
    // The answer of the call hierarchy commands. Each call names another member: one that calls the
    // member asked about, one it calls, or one it implements or overrides. For the member at a
    // place there is one call, which names that member itself.
    public class CallHierarchyResponse
    {
        public CallHierarchyResponse()
        {
            Calls = new List<CallHierarchyCall>();
        }

        public IList<CallHierarchyCall> Calls { get; }
    }

    public class CallHierarchyCall
    {
        public CallHierarchyCall()
        {
            CallSites = new List<ResponseLocation>();
        }

        public CallHierarchyMember Member { get; set; }

        // Where the calls are made: in the member that calls, for both callers and callees
        public IList<ResponseLocation> CallSites { get; }

        // For a member that is implemented or overridden: whether it is a member of an interface
        public bool IsInterfaceMember { get; set; }
    }

    public class CallHierarchyMember
    {
        // Type.Member(ParameterTypes)
        public string Name { get; set; }

        // Method, Constructor, Property, Event or Field
        public string Kind { get; set; }

        public string ContainerName { get; set; }

        // The name in the declaration. The member is asked about again at this place.
        public ResponseLocation Location { get; set; }
    }
}
