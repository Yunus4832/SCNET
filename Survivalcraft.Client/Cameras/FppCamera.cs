namespace Game.Cameras;

public class FppCamera(GameWidget gameWidget) : BasePerspectiveCamera(gameWidget)
{
    public override bool UsesMovementControls => false;

    public override bool IsEntityControlEnabled => true;

    public override void Activate(Camera previousCamera)
    {
        SetupPerspectiveCamera(previousCamera.ViewPosition, previousCamera.ViewDirection, previousCamera.ViewUp);
    }

    public override void Update(float dt)
    {
        if (GameWidget.Target == null)
        {
            return;
        }

        var matrix = Matrix.CreateFromQuaternion(GameWidget.Target.ComponentCreaturePose.EyeRotation);
        matrix.Translation =
            GameWidget.Target.Entity.FindComponent<ComponentCreatureModel>(true)!.VisualEyePosition;
        SetupPerspectiveCamera(matrix.Translation, matrix.Forward, matrix.Up);
    }
}
