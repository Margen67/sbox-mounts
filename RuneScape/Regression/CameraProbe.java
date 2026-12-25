package rt4;
import java.io.*;
import java.nio.file.*;
import java.util.*;

public final class CameraProbe {
    public static void main(String[] args) throws Exception {
        try (Scanner in = new Scanner(Paths.get("points")); PrintWriter out = new PrintWriter("pixels")) {
            while (in.hasNextInt()) {
                int x=in.nextInt(), y=in.nextInt(), z=in.nextInt();
                int pitch=in.nextInt() & 2047, yaw=in.nextInt();
                // Shift the origin into the client scene. Terrain is supplied as absolute point height.
                Camera.calculateRenderPosition(6656,334,z,0,yaw,6656,pitch);
                for (int i=0; i<9; i++) {
                    int px=in.nextInt(), py=in.nextInt(), pz=in.nextInt();
                    ScriptRunner.projectToScreen(384,256,6656+py-y,-pz,288,6656+px-x,256);
                    out.println(ScriptRunner.screenX + " " + ScriptRunner.screenY);
                }
            }
        }
    }
}
