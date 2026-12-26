import java.nio.ByteBuffer;
import java.time.Duration;
import java.util.HexFormat;
import tuwien.auto.calimero.IndividualAddress;
import tuwien.auto.calimero.mgmt.ManagementClientImpl;

/** Read-only System B layout discovery. No absolute addresses are taken from the product. */
public final class SystemBLayout {
    @FunctionalInterface
    interface Reader { byte[] property(int index,int pid) throws Exception; }
    record Definition(String app,int groups,int links,int slots,int bytes) {
        Definition {
            check(app!=null && app.matches("[0-9A-F]{10}"),"APP");
            check(groups>0 && links>0 && slots>0 && bytes>0 &&
                    6L+2L*groups+4L*links+2L*slots+bytes<=65536,"CAPACITY");
        }
        int length(int i){
            return switch(i){
                case 1 -> 2+groups*2; case 2 -> 2+links*4;
                case 3 -> 2+slots*2; case 4 -> bytes;
                default -> throw new IllegalArgumentException("LAYOUT_INDEX");
            };
        }
    }
    record Segment(int index,int start,int used,int capacity,int format,int crc){
        int address(int offset,int size){
            check(offset>=0 && size>0 && size<=48 && offset<=capacity-size,"RANGE");
            return start+offset;
        }
    }
    private final Segment[] segments=new Segment[5];
    Segment segment(int index){return segments[index];}
    private static void check(boolean valid,String code){
        if(!valid)throw new IllegalStateException("LAYOUT_"+code);
    }
    private static int number(byte[] value,int width,String code){
        check(value!=null && value.length==width,code);
        int v=0;
        for(byte b:value)v=(v<<8)|(b&255);
        return v;
    }
    private SystemBLayout(){}
    static SystemBLayout discover(Reader reader,Definition db)throws Exception{
        var found=new SystemBLayout();
        check(number(reader.property(0,12),2,"MAKER")==Integer.parseInt(db.app.substring(0,4),16),"MAKER");
        check(HexFormat.of().withUpperCase().formatHex(reader.property(4,13)).equals(db.app),"APP");
        int[] types={0,1,2,9,3};
        for(int i=1;i<=4;i++){
            check(number(reader.property(i,1),2,"TYPE_"+i)==types[i],"TYPE_"+i);
            check(number(reader.property(i,5),1,"STATE_"+i)==1,"STATE_"+i);
            int base=number(reader.property(i,7),4,"POINTER_"+i);
            int capacity=db.length(i);
            check(base>0 && base<=65536-capacity,"RANGE_"+i);
            byte[] raw=reader.property(i,27);
            check(raw!=null && raw.length==8,"MCB_"+i);
            var data=ByteBuffer.wrap(raw);
            int used=data.getInt(),format=Short.toUnsignedInt(data.getShort()),crc=Short.toUnsignedInt(data.getShort());
            check(used>=2 && used<=capacity && (i<3?(used-2)%(i==1?2:4)==0:used==capacity),"LENGTH_"+i);
            for(int j=1;j<i;j++){
                var other=found.segment(j);
                check(base>=other.start+other.capacity || other.start>=base+capacity,"OVERLAP_"+j+"_"+i);
            }
            found.segments[i]=new Segment(i,base,used,capacity,format,crc);
        }
        check(number(reader.property(4,6),1,"RUN")==1,"RUN");
        return found;
    }
    static void report(String target,Definition db,SystemBLayout layout){
        for(int i=1;i<=4;i++){
            var s=layout.segment(i);
            System.out.printf("SEGMENT|%d|%04X|%d|%d|%04X|%04X%n",i,s.start,s.used,s.capacity,s.format,s.crc);
        }
        System.out.println("LAYOUT_OK|"+target+"|"+db.app);
    }
    public static void main(String[] args)throws Exception{
        check(args.length==6,"ARGS");
        var target=new IndividualAddress(args[0]);
        check(target.toString().equals(args[0]) && target.getDevice()>0 && !target.equals(PirCycleTrial.TOOL),"TARGET");
        var db=new Definition(args[1],Integer.parseInt(args[2]),Integer.parseInt(args[3]),
                Integer.parseInt(args[4]),Integer.parseInt(args[5]));
        String selector=KitUsb.configured();
        try(var link=KitUsb.open(KitUsb.discover(selector),PirCycleTrial.TOOL,selector);
            var client=new ManagementClientImpl(link);var dest=client.createDestination(target,true)){
            client.responseTimeout(Duration.ofSeconds(5));
            check(number(client.readDeviceDesc(dest,0),2,"MASK")==0x07B0,"MASK");
            var layout=discover((i,p)->client.readProperty(dest,i,p,1,1),db);
            report(args[0],db,layout);
        }
    }
}
