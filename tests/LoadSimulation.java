import java.nio.file.*;
import java.util.*;
import java.nio.ByteBuffer;

public class LoadSimulation implements PirApplicationLoad.Bus {
    byte[][] ram=new byte[5][];
    // Bytes past the active length must survive a shrink and may be nonzero on the next growth.
    byte[][] storage=new byte[5][];
    byte[][] control=new byte[5][];
    int[] state={0,1,1,1,1,0};
    int writes,fail;
    LoadSimulation(byte[][] image,int f){
        fail=f;
        for(int i=1;i<=4;i++){
            ram[i]=image[i].clone();
            storage[i]=new byte[i==1?1402:i==2?2802:image[i].length];
            Arrays.fill(storage[i],(byte)0xA5);
            control[i]=PirApplicationLoad.control(ram[i]);
        }
    }
    public void pause(int ms){}
    public byte[] prop(int i,int pid){
        if(i==0) return HexFormat.of().parseHex(switch(pid){case 12->"0337";case 15->"30303030303030303430";case 78->"0037FFFFFF01";case 54->"00";default->throw new AssertionError();});
        return switch(pid) {
            case 1 ->new byte[]{0,(byte)PirApplicationLoad.TYPE[i]};
            case 5 ->new byte[]{(byte)state[i]};
            case 7 ->ByteBuffer.allocate(4).putInt(i==5?0:PirApplicationLoad.BASE[i]).array();
            case 13->PirApplicationLoad.APP.clone();
            case 27->control[i].clone();
            default->throw new AssertionError();
        };
    }
    public void property(int i,int pid,byte[] data){
        if(i==0||i>4||pid!=5||data.length!=10)throw new AssertionError();
        if(data[0]==4){state[i]=0;return;}
        if(data[0]==1 && state[i]==0){state[i]=2;return;}
        if(data[0]==3 && state[i]==2 && data[1]==11){
            int size=ByteBuffer.wrap(data).getInt(2);
            if(size<2 || size>storage[i].length || (i>=3 && size!=ram[i].length))throw new AssertionError("allocation");
            System.arraycopy(ram[i],0,storage[i],0,ram[i].length);
            ram[i]=Arrays.copyOf(storage[i],size);
            control[i]=ByteBuffer.allocate(8).putInt(size).putInt(0xffffff).array();
            if((data[6]&1)==1) Arrays.fill(ram[i],data[7]);
            return;
        }
        if(data[0]==2 && state[i]==2){control[i]=PirApplicationLoad.control(ram[i]);state[i]=1;return;}
        throw new AssertionError();
    }
    public byte[] read(int i,int pos,int size){
        if(pos<0 || size<1 || size>12 || pos+size>storage[i].length)throw new AssertionError("read range");
        if(pos+size<=ram[i].length)return Arrays.copyOfRange(ram[i],pos,pos+size);
        System.arraycopy(ram[i],0,storage[i],0,ram[i].length);
        return Arrays.copyOfRange(storage[i],pos,pos+size);
    }
    public void write(int i,int pos,byte[] data){
        if(state[i]!=2 || data.length>12 || i<1 || i>4)throw new AssertionError();
        if(++writes==fail)throw new IllegalStateException("SIM_INTERRUPT");
        System.arraycopy(data,0,ram[i],pos,data.length);
    }
    public static void main(String[] args)throws Exception {
        byte[] p=Files.readAllBytes(Path.of(args[0])),t=Files.readAllBytes(Path.of(args[1]));
        byte[][] data=PirApplicationLoad.image(p,t);
        String[] signatures={"","0000000400FF2901","0000000600FFBC7E","0000022A00FF0A79","0000100000FF0AF1"};
        for(int i=1;i<=4;i++)if(!signatures[i].equals(PirApplicationLoad.HEX.formatHex(PirApplicationLoad.control(data[i]))))throw new AssertionError();
        for(int failure:new int[]{0,1,321,343,391}){
            var bus=new LoadSimulation(data,failure);
            if(failure!=0){
                try{PirApplicationLoad.program(bus,data);throw new AssertionError();}
                catch(IllegalStateException e){if(!e.getMessage().equals("SIM_INTERRUPT"))throw e;}
                bus.fail=0;bus.writes=0;
            }
            PirApplicationLoad.program(bus,data);
            PirApplicationLoad.verify(bus,data,"SIMULATION");
            if(bus.writes!=391 || !Arrays.deepEquals(data,bus.ram))throw new AssertionError();
            System.out.println("SIMULATION_PASS failAt="+failure);
        }
    }
}
