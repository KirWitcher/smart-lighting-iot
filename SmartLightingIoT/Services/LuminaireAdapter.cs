namespace SmartLightingIoT.Services;
public sealed record AdapterResult(string Status, double? Brightness);
public interface ILuminaireAdapter { AdapterResult Send(string mode, double brightness); }
// Це імітатор протоколу підтвердження, а не фізичний світильник.
public sealed class SimulatedLuminaireAdapter : ILuminaireAdapter
{
    public AdapterResult Send(string mode, double brightness) => mode switch
    {
        "ack" => new("simulated-ack", brightness),
        "reject" => new("simulated-reject", null),
        _ => new("simulated-timeout", null)
    };
}
