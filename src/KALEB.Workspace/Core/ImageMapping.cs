using KALEB.Contracts;

namespace KALEB.Workspace;

public class ImageMapping
{
    public static QuadF ToWorkspaceQuad_TL_TR_BR_BL(WorkspaceV31.ImageData dto)
    {
        // JSON meaning:
        // 0 = BR, 1 = TR, 2 = BL, 3 = TL
        return new QuadF(
            (float)dto.Y0, (float)dto.X0, // TL
            (float)dto.Y2, (float)dto.X2, // TR
            (float)dto.Y3, (float)dto.X3, // BR
            (float)dto.Y1, (float)dto.X1  // BL
        );
    }

}
