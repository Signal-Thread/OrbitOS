namespace OrbitOS.Core.Tests;

public class ActionButtonTests
{
    [Fact]
    public void Labels_and_mirrored_state()
    {
        Assert.Equal("Lights", ScActionNames.Display("v_lights"));
        Assert.Equal("Landing gear", ScActionNames.Display("v_toggle_landing_system"));
        Assert.Equal("Ifcs toggle esp", ScActionNames.Display("v_ifcs_toggle_esp"));

        var vehicle = new ScVehicle("Cutlass", "DRAK_Cutlass_Black", "Drake", "Spaceship", 1, 1, 0, 1, 1, null, false,
            "Deployed", null, null, true, LightsOn: true)
        {
            GearState = ScDeployment.Deployed,
            DoorState = new ScDoors(ScDoorOpenState.Closed, ScDoorLockState.Locked),
            QuantumTravel = new ScQuantumTravel(ScQuantumState.Aligning, 0.5f, 0.2f, null, null, null),
        };
        var snap = ScTelemetrySnapshot.Empty with { Vehicle = vehicle };

        Assert.Equal(new ScActionState("On", true), ScActionMirror.For("v_lights", snap));
        Assert.Equal(new ScActionState("Deployed", true), ScActionMirror.For("v_toggle_landing_system", snap));
        Assert.Equal(new ScActionState("Closed", false), ScActionMirror.For("v_toggle_all_doors", snap));
        Assert.Equal(new ScActionState("Locked", true), ScActionMirror.For("v_toggle_all_doorlocks", snap));
        Assert.Equal("Aligning", ScActionMirror.For("v_toggle_quantum_mode", snap)?.Text);
        Assert.Null(ScActionMirror.For("v_ifcs_toggle_esp", snap));
        Assert.Null(ScActionMirror.For("v_lights", ScTelemetrySnapshot.Empty));
    }
}
