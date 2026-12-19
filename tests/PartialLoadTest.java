import java.nio.file.*;
import java.util.*;

public final class PartialLoadTest {
    static class Bus extends LoadSimulation {
        final Set<Integer> touched=new LinkedHashSet<>();
        int length;
        Bus(byte[][] image) {super(image,0);}
        @Override public void property(int i,int pid,byte[] data) {
            touched.add(i);
            if(data[0]==3 && data[6]!=0)throw new AssertionError("partial load would fill the segment");
            super.property(i,pid,data);
        }
        @Override public byte[] prop(int i,int pid) {
            if(i==4 && pid==6)return new byte[]{(byte)(state[i]==1?1:0)};
            return super.prop(i,pid);
        }
        @Override public void write(int i,int offset,byte[] data){
            length+=data.length;super.write(i,offset,data);
        }
    }
    static byte[][] copy(byte[][] original){
        var out=original.clone();
        for(int i=1;i<=4;i++)out[i]=original[i].clone();
        return out;
    }
    static void check(boolean ok,String name){if(!ok)throw new AssertionError(name);}
    public static void main(String[] args)throws Exception{
        byte[] par=Files.readAllBytes(Path.of(args[0])),tables=Files.readAllBytes(Path.of(args[1]));
        byte[][] origin=PirApplicationLoad.image(par,tables);
        var empty=new Bus(origin);
        check(PirPartial.select(empty,origin,origin).isEmpty(),"no operation");
        PirApplicationLoad.unload(empty,()->{},Set.of(1,2,3,4));
        check(empty.writes==0 && empty.state[1]==0 && empty.state[2]==0 && empty.state[3]==0 && empty.state[4]==0 &&
            empty.prop(4,6)[0]==0 && Arrays.deepEquals(origin,empty.ram),"independent unload");
        var restored=new LoadSimulation(origin,0);
        restored.state=empty.state.clone();
        PirApplicationLoad.program(restored,origin);
        PirApplicationLoad.verify(restored,origin,"UNLOAD_RECOVER");
        for(int mode=1;mode<=3;mode++){
            var next=copy(origin);var bus=new Bus(origin);
            if((mode&1)!=0)next[4][1]=15;
            if((mode&2)!=0)next[1][3]=2;
            var selection=PirPartial.select(bus,origin,next);
            var expected=mode==1?Set.of(4):mode==2?Set.of(1,2,3):Set.of(1,2,3,4);
            check(selection.equals(expected),"scope");
            PirPartial.load(bus,origin,next,selection,()->{});
            check(bus.touched.equals(expected) && bus.length==Integer.bitCount(mode),"write count or scope");
            PirApplicationLoad.verify(bus,next,"DELTA");
            PirPartial.load(bus,next,origin,selection,()->{});
            PirApplicationLoad.verify(bus,origin,"DELTA_RESTORE");
        }
        var stale=new Bus(origin);stale.control[4][7]^=1;
        var selected=PirPartial.select(stale,origin,origin);
        check(selected.equals(Set.of(4)),"stale CRC detection");
        PirPartial.load(stale,origin,origin,selected,()->{});
        check(stale.writes==0 && Arrays.equals(stale.control[4],PirApplicationLoad.control(origin[4])),"CRC repair");
        var mismatch=new Bus(origin);mismatch.ram[4][1]^=1;
        try{PirPartial.load(mismatch,origin,origin,Set.of(4),()->{});throw new AssertionError("stale device");}
        catch(IllegalStateException ok){check(mismatch.touched.isEmpty(),"events before checks");}
        var stopped=new Bus(origin);var target=copy(origin);target[4][0]++;
        try{PirPartial.load(stopped,origin,target,Set.of(4),()->{if(stopped.state[4]==2)throw new java.util.concurrent.CancellationException();});
            throw new AssertionError("cancel ignored");}catch(java.util.concurrent.CancellationException ok){check(stopped.writes==0,"cancel");}
        System.out.println("PASS independent unload, recovery, selective loading, CRC, stale baseline, cancellation");
    }
}
