import java.nio.ByteBuffer;
import java.nio.file.Path;
import java.util.Arrays;

public class DimmerTransferTest extends LoadSimulation {
    boolean wrongOrder, wrongLayout;
    int starts;
    boolean combined,wrongApp;
    DimmerTransferTest(byte[][] data) {
        super(data,0);
        combined=data[4].length==547;
        storage[1]=new byte[combined?180:92];
        storage[2]=new byte[combined?358:182];
    }
    public PirApplicationLoad.Layout layout(){return combined?PirApplicationLoad.Layout.F023_V2:PirApplicationLoad.Layout.F023;}
    public byte[] prop(int i,int pid){
        if(i==0 && pid==15 && !wrongOrder)return "0000000030".getBytes(java.nio.charset.StandardCharsets.US_ASCII);
        if(i==4 && pid==13)return new byte[]{3,55,(byte)0xf0,35,(byte)(combined!=wrongApp?2:1)};
        if(i==4 && pid==6)return new byte[]{1};
        if(pid==7 && !wrongLayout)return ByteBuffer.allocate(4).putInt(layout().base[i]).array();
        return super.prop(i,pid);
    }
    public void write(int i,int p,byte[] data){
        layout().location(i,p,data.length);
        super.write(i,p,data);
    }
    public void property(int i,int pid,byte[] b){
        if(i==4 && b[0]==3 && b[7]!=0)throw new AssertionError("fill");
        super.property(i,pid,b);
    }
    static void failIf(boolean bad){if(bad)throw new AssertionError();}
    interface Job{void run()throws Exception;}
    static void reject(Job job)throws Exception{
        try{job.run();}catch(IllegalStateException ok){return;}
        throw new AssertionError("did not refuse");
    }
    boolean send(byte[][] prior,byte[][] target)throws Exception{
        boolean changed=PirCommission.transfer(this,prior,target,()->{},()->{starts++;});
        PirCommission.checkRecords(this,target);
        failIf(!Arrays.deepEquals(ram,target));
        return changed;
    }
    public static void main(String[] args)throws Exception{
        var dir=Path.of(args[0]);
        if(java.nio.file.Files.exists(dir.resolve("combined-default"))){
            var four=PirCommission.Plan.load(dir.resolve("combined-default"),true).segments();
            var eight=PirCommission.Plan.load(dir.resolve("combined-eight"),true).segments();
            var partial=PirCommission.Plan.load(dir.resolve("combined-partial"),true).segments();
            var m=new DimmerTransferTest(four);
            m.wrongApp=true;reject(()->m.send(null,eight));m.wrongApp=false;
            m.wrongLayout=true;reject(()->m.send(null,eight));m.wrongLayout=false;
            reject(()->m.layout().location(4,546,2));
            failIf(m.starts!=0 || m.writes!=0 || !m.send(null,eight));
            int checkpoint=m.writes;
            failIf(!m.send(eight,partial) || m.writes!=checkpoint+1 || m.send(partial,partial));
            reject(()->m.send(eight,four));
            failIf(!m.send(partial,four));
            System.out.println("PASS F023-02 4/8 full, H partial, no-op, wrong application, stale and boundaries");
        }
        var blank=PirCommission.Plan.load(dir.resolve("default"),true).segments();
        var hb=PirCommission.Plan.load(dir.resolve("heartbeat"),true).segments();
        var slow=PirCommission.Plan.load(dir.resolve("period"),true).segments();
        var normal=PirCommission.Plan.load(dir.resolve("normal"),true).segments();
        var stairs=PirCommission.Plan.load(dir.resolve("stairs"),true).segments();
        var b=new DimmerTransferTest(blank);
        b.wrongOrder=true;reject(()->b.send(null,hb));b.wrongOrder=false;
        b.wrongLayout=true;reject(()->b.send(null,hb));b.wrongLayout=false;
        reject(()->b.layout().location(4,274,2));
        reject(()->PirCommission.Plan.dimmer(hb[4],new byte[96]));
        reject(()->PirCommission.Plan.load(dir.resolve("heartbeat"),false));
        var links=java.nio.file.Files.readAllBytes(dir.resolve("heartbeat/bindings.bin"));
        reject(()->PirCommission.Plan.dimmer(blank[4],links));
        failIf(b.starts!=0 || b.writes!=0);
        failIf(!b.send(null,hb));
        int old=b.writes;
        failIf(!b.send(hb,slow) || b.writes!=old+1);
        old=b.writes;
        failIf(b.send(slow,slow) || b.writes!=old);
        failIf(!b.send(slow,normal) || !b.send(normal,stairs));
        failIf(!b.send(stairs,blank));
        reject(()->b.send(hb,slow));
        failIf(b.starts!=5);
        System.out.println("PASS F023 simulation, full, one-byte partial, no-op, grow/shrink, stale and wrong device");
    }
}