import java.nio.file.*;
import java.util.*;

/** Compare identical saved partial plans offline, including bytes beyond the old table ends. */
public class PartialReplayTest extends LoadSimulation {
    int pauses, properties, reads, written, controls;
    PartialReplayTest(byte[][] old){super(old,0);}
    public void pause(int ms){pauses+=ms;}
    public byte[] prop(int i,int pid){
        properties++;
        if(i==4 && pid==6)return new byte[]{1};
        if(i==5 && pid==6)return new byte[]{0};
        return super.prop(i,pid);
    }
    public void property(int i,int pid,byte[] data){controls++;super.property(i,pid,data);}
    public byte[] read(int i,int pos,int size){reads++;return super.read(i,pos,size);}
    public void write(int i,int pos,byte[] data){written+=data.length;super.write(i,pos,data);}
    static void replay(Path folder)throws Exception{
        var old=PirProjectLoad.Config.load(folder.resolve("expected")).segments();
        var goal=PirProjectLoad.Config.load(folder.resolve("target")).segments();
        var bus=new PartialReplayTest(old);
        Path log=folder.resolveSibling(folder.getFileName().toString().replace(".plan",".log"));
        if(Files.isRegularFile(log)){
            // For growth, untouched bytes already matched the desired image.
            for(int i=1;i<=2;i++)for(int p=old[i].length;p<goal[i].length;p++)
                bus.storage[i][p]=goal[i][p];
            var re=java.util.regex.Pattern.compile("PARTIAL_WRITE (\\d+) offset=(\\d+) .*?before=([a-fA-F0-9]+)");
            for(String line:Files.readAllLines(log)){
                var m=re.matcher(line);
                if(!m.find())continue;
                int i=Integer.parseInt(m.group(1)),pos=Integer.parseInt(m.group(2));
                var before=HexFormat.of().parseHex(m.group(3));
                System.arraycopy(before,0,bus.storage[i],pos,before.length);
            }
        }
        PirCommission.transfer(bus,old,goal,()->{},()->{});
        if(!Arrays.deepEquals(bus.ram,goal))throw new AssertionError("RAM mismatch");
        for(int i=1;i<=4;i++)if(bus.state[i]!=1 || !Arrays.equals(bus.control[i],PirApplicationLoad.control(goal[i])))
            throw new AssertionError("control mismatch "+i);
        System.out.printf("REPLAY_PASS %s properties=%d reads=%d writes=%d bytes=%d controls=%d waitMs=%d%n",
            folder.getFileName(),bus.properties,bus.reads,bus.writes,bus.written,bus.controls,bus.pauses);
    }
    public static void main(String[] args)throws Exception{
        for(String path:args)replay(Path.of(path));
    }
}
