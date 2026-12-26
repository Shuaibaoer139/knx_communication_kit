import java.nio.ByteBuffer;
import java.util.HexFormat;

/** Property-only replay, without a memory, write or restart interface. */
public final class SystemBLayoutTest {
    static final HexFormat hex=HexFormat.of();
    static byte[] int32(int n){return ByteBuffer.allocate(4).putInt(n).array();}
    static class Capture implements SystemBLayout.Reader {
        String app="008500B310";
        int[] start={0,0x2000,0x257A,0x306C,0x375E};
        String[] control={"","0000000200321D0F","0000000200321D0F","0000037A003268B3","0000180000321533"};
        int[] types={0,1,2,9,3};
        int state=1;
        public byte[] property(int index,int pid){
            if(index==0 && pid==12)return hex.parseHex(app.substring(0,4));
            if(index==4 && pid==13)return hex.parseHex(app);
            if(index==4 && pid==6)return new byte[]{1};
            return switch(pid){
                case 1 -> new byte[]{0,(byte)types[index]};
                case 5 -> new byte[]{(byte)state};
                case 7 -> int32(start[index]);
                case 27 -> hex.parseHex(control[index]);
                default -> throw new AssertionError("unexpected PID "+pid);
            };
        }
    }
    static void check(boolean value){if(!value)throw new AssertionError();}
    static void reject(SystemBLayout.Reader r,SystemBLayout.Definition db,String reason)throws Exception{
        try{SystemBLayout.discover(r,db);}catch(IllegalStateException e){
            check(e.getMessage().equals("LAYOUT_"+reason));return;
        }
        throw new AssertionError("accepted "+reason);
    }
    public static void main(String[] args)throws Exception{
        var db=new SystemBLayout.Definition("008500B310",700,700,444,6144);
        var c=new Capture();
        var g=SystemBLayout.discover(c,db);
        check(g.segment(1).used()==2 && g.segment(1).capacity()==1402);
        check(g.segment(4).start()-g.segment(3).start()-g.segment(3).capacity()==888);
        check(g.segment(4).address(6143,1)==0x4F5D);
        check(g.segment(4).crc()==0x1533);
        c.start[4]=0x3700;
        check(SystemBLayout.discover(c,db).segment(4).address(10,4)==0x370a);
        c.start[4]=0x33e5;reject(c,db,"OVERLAP_3_4");
        c.start[4]=0xfffe;reject(c,db,"RANGE_4");
        c.start[4]=0;reject(c,db,"RANGE_4");
        c.start[4]=-1;reject(c,db,"RANGE_4");
        c=new Capture();c.start[2]=0x2002;reject(c,db,"OVERLAP_1_2");
        c=new Capture();c.control[3]="00000378003268B3";reject(c,db,"LENGTH_3");
        c=new Capture();c.control[1]="0000000500320000";reject(c,db,"LENGTH_1");
        c=new Capture();c.control[2]="0000000200";reject(c,db,"MCB_2");
        c=new Capture();c.state=2;reject(c,db,"STATE_1");
        c=new Capture();c.types[3]=2;reject(c,db,"TYPE_3");
        c=new Capture();c.app="008500B311";reject(c,db,"APP");
        c.app="033700B310";reject(c,db,"MAKER");
        // Unknown manufacturer, separate capacities, gaps and a different control format.
        c.app="1234000701";c.start=new int[]{0,0x100,0x200,0x320,0x580};
        c.control=new String[]{"","0000000600FF0000","0000000A00FF0000","0000001600FF0000","0000011300FF0000"};
        var other=SystemBLayout.discover(c,new SystemBLayout.Definition(c.app,10,30,10,275));
        check(other.segment(2).capacity()==122 && other.segment(2).used()==10);
        check(other.segment(4).start()==0x580 && other.segment(4).format()==255);
        System.out.println("PASS System B live-property replay, relocated layouts, synthetic vendor and failure checks");
    }
}
