using SmartLightingIoT.Models;
namespace SmartLightingIoT.Services;
// API та імітатор мають спільну межу приймання сенсорних подій.
public interface ISensorAdapter
{
    (Observation? Observation, ControlDecision? Decision, string? Error) Receive(SensorMessage message);
}
