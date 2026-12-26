import java.nio.ByteBuffer;
import java.nio.file.*;
import java.util.*;

/** Offline bus for the foreign MergedProcedure path. No USB access. */
public class MergedCommissionTest implements PirApplicationLoad.Bus {
    final MergedCommission.Profile profile=MergedCommission.SENSOR;
    byte[][] data;
    int[] status={0,1,1,1,1};
    boolean wrong, moved, corrupt;
    int events, writes, commits;
    MergedCommissionTest(MergedCommission.Plan image){
        data=new byte[5][];
        for(int i=1;i<=4;i++)data[i]=image.parts()[i].clone();
    }
    public int fillByte(){return 255;}
    public byte[] prop(int i,int pid){
        if(i==0)return switch(pid){
            case 12 -> new byte[]{0,(byte)(wrong?0:0x85)};
            case 11 -> HexFormat.of().parseHex("008500010203");
            case 78 -> HexFormat.of().parseHex(profile.hardware());
            case 15 -> profile.order().getBytes(java.nio.charset.StandardCharsets.US_ASCII);
            case 54 -> new byte[]{0};
            default -> throw new AssertionError();
        };
        return switch(pid){
            case 1 -> new byte[]{0,(byte)PirApplicationLoad.TYPE[i]};
            case 5 -> new byte[]{(byte)status[i]};
            case 6 -> new byte[]{1};
            case 7 -> ByteBuffer.allocate(4).putInt(profile.approvedStarts()[i]+(moved?1:0)).array();
            case 13 -> HexFormat.of().parseHex(profile.app());
            case 66 -> HexFormat.of().parseHex(profile.app().substring(4));
            case 27 -> MergedCommission.control(data[i]);
            default -> throw new AssertionError();
        };
    }
    public void property(int i,int pid,byte[] b){
        if(commits==0||pid!=5||i<1||i>4)throw new AssertionError();
        events++;
        switch(b[0]){
            case 4:status[i]=0;break;
            case 1:status[i]=2;break;
            case 3:
                if(b[6]!=(i==4 && commits==1?1:0) || b[7]!=(byte)(i==4?255:0))throw new AssertionError();
                data[i]=Arrays.copyOf(data[i],ByteBuffer.wrap(b).getInt(2));break;
            case 2:status[i]=1;break;
            default:throw new AssertionError();
        }
    }
    public byte[] read(int i,int o,int len){return Arrays.copyOfRange(data[i],o,o+len);}
    public void write(int i,int o,byte[] b){
        if(o<0 || o+b.length>data[i].length)throw new AssertionError("write out of range");if(status[i]!=2)throw new AssertionError();
        System.arraycopy(b,0,data[i],o,b.length);writes+=b.length;
        if(corrupt)data[i][o]^=1;
    }
    public void pause(int n){}
    interface Operation{void run()throws Exception;}
    static void reject(Operation r)throws Exception{
        try{r.run();}catch(IllegalStateException e){return;}throw new AssertionError("accepted invalid input");
    }
    public static void main(String[] args)throws Exception{
        var p=MergedCommission.SENSOR;
        var dir=Path.of(args[0]);
        var base=MergedCommission.load(p,dir.resolve("original"));
        var full=MergedCommission.load(p,dir.resolve("full"));
        var part=MergedCommission.load(p,dir.resolve("part"));
        var bus=new MergedCommissionTest(base);
        if(!HexFormat.of().formatHex(bus.prop(4,27)).equals("0000180000321533"))throw new AssertionError();
        bus.wrong=true;reject(()->MergedCommission.identity(bus,p));bus.wrong=false;
        bus.moved=true;reject(()->MergedCommission.identity(bus,p));bus.moved=false;
        MergedCommission.identity(bus,p);
        var layout=SystemBLayout.discover(bus::prop,p.definition());
        reject(()->layout.segment(4).address(6143,2));
        var group=MergedCommission.load(p,dir.resolve("groups"));
        var both=MergedCommission.load(p,dir.resolve("both"));
        String text=Files.readString(dir.resolve("full.flow"));
        var all=MergedCommission.Procedure.parse(p,null,full,text);
        var delta=MergedCommission.Procedure.parse(p,full,part,Files.readString(dir.resolve("part.flow")));
        var ga=MergedCommission.Procedure.parse(p,part,group,Files.readString(dir.resolve("groups.flow")));
        var combined=MergedCommission.Procedure.parse(p,group,both,Files.readString(dir.resolve("both.flow")));
        var same=MergedCommission.Procedure.parse(p,part,part,Files.readString(dir.resolve("same.flow")));
        for(String invalid:new String[]{text.replace("W4","W5"),text.replace("L4","L1"),text.replace("A4:255","A4:0"),
            text.replace("00B310 ap1","00B311 ap1"),text+" C1",text.replace(" W1",""),text.replace("U4","W4")})
            reject(()->MergedCommission.Procedure.parse(p,null,full,invalid));
        reject(()->MergedCommission.Procedure.parse(p,full,part,text));
        reject(()->MergedCommission.transfer(bus,p,full,part,delta,()->bus.commits++));
        if(bus.events!=0||bus.commits!=0)throw new AssertionError();
        MergedCommission.transfer(bus,p,null,full,all,()->bus.commits++);
        MergedCommission.records(bus,full,"FULL");
        bus.writes=0;bus.events=0;
        MergedCommission.transfer(bus,p,full,part,delta,()->bus.commits++);
        if(bus.writes!=1||bus.events!=4)throw new AssertionError("parameter delta");
        MergedCommission.records(bus,part,"PART");
        if(MergedCommission.transfer(bus,p,part,part,same,()->bus.commits++)||bus.commits!=2)throw new AssertionError("noop");
        bus.writes=0;bus.events=0;
        MergedCommission.transfer(bus,p,part,group,ga,()->bus.commits++);
        if(bus.writes!=900 || bus.events!=12)throw new AssertionError("table-only");
        MergedCommission.records(bus,group,"GROUP");
        bus.writes=0;bus.events=0;
        MergedCommission.transfer(bus,p,group,both,combined,()->bus.commits++);
        if(bus.writes!=901 || bus.events!=16)throw new AssertionError("combined");
        MergedCommission.records(bus,both,"BOTH");
        var restore=MergedCommission.Procedure.parse(p,null,base,Files.readString(dir.resolve("original.flow")));
        bus.commits=0;
        MergedCommission.transfer(bus,p,null,base,restore,()->bus.commits++);
        MergedCommission.records(bus,base,"RESTORE");
        bus.corrupt=true;bus.commits=0;
        reject(()->MergedCommission.transfer(bus,p,null,full,all,()->bus.commits++));
        System.out.println("PASS merged procedures: full, par, grp, par+grp, no-op, restore, CRC, stale, invalid steps");
    }
}