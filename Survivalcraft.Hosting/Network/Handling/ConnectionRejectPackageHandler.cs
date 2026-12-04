namespace Game.Network.Handling;

public sealed class ConnectionRejectPackageHandler : PackageHandlerBase<ConnectionRejectPackage>
{
    public override void Handle(ConnectionRejectPackage package, PackageReceiveContext context)
    {
        if (context.IsServer) { return; }

        var netNode = context.Node;
        if (netNode == null)
        {
            return;
        }

        netNode.Stop(package.Reason);
    }
}
