using LibMotionCap;

public sealed class BodyComparison : BodyLandmarks
{
    public void Update(LimbComparison comparison, int frame, bool assisted, bool perspective)
    {
        var camera=comparison.Camera;
        if(perspective && camera.InverseFocal==0) camera=new PoseCamera(53.130102f,0);
        Reconstruct(comparison.Sample(frame),comparison.Results,frame,camera,assisted);
    }
}
