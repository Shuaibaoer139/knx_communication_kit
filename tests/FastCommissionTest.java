import java.nio.file.*;
import java.util.*;

public class FastCommissionTest {
    static final class Bus extends LoadSimulation {
        int reads,bytes,unloads,commits,controls,delay;
        boolean slowState,lagging;
        int staleState;
        @Override public void pause(int ms){delay+=ms;}
        int peiRun,peiPointer;
        byte[] peiId=new byte[5];
        Bus(byte[][] image){super(image,0);}
        @Override public byte[] prop(int i,int pid){
            if(pid==5 && lagging){lagging=false;return new byte[]{(byte)staleState};}
            if(i==5 && pid==6)return new byte[]{(byte)peiRun};
            if(i==5 && pid==7)return java.nio.ByteBuffer.allocate(4).putInt(peiPointer).array();
            if(i==5 && pid==13)return peiId.clone();
            if(i==4 && pid==6)return new byte[]{1};
            return super.prop(i,pid);
        }
        @Override public void property(int i,int pid,byte[] data){
            controls++;
            if(slowState && data[0]!=3){lagging=true;staleState=state[i];}
            if(data[0]==4){check(commits==1);unloads++;}
            super.property(i,pid,data);
        }
        @Override public byte[] read(int i,int pos,int size){
            reads++;bytes+=size;
            return super.read(i,pos,size);
        }
        boolean run(byte[][] old,byte[][] target)throws Exception{
            return PirCommission.transfer(this,old,target,()->{},()->{
                if(old==null)check(reads==0);
                commits++;
            });
        }
    }
    static void check(boolean ok){if(!ok)throw new AssertionError();}
    static byte[][] copy(byte[][] data){
        return Arrays.stream(data).map(b->b==null?null:b.clone()).toArray(byte[][]::new);
    }
    static void reject(Bus bus,byte[][] old,byte[][] goal,String reason)throws Exception{
        try{bus.run(old,goal);throw new AssertionError("unexpected write");}
        catch(IllegalStateException e){check(e.getMessage().contains(reason));}
        check(bus.writes==0 && bus.unloads==0 && bus.commits==0);
    }
    public static void main(String[] args)throws Exception{
        Path dir=Path.of(args[0]);
        byte[][] old=PirApplicationLoad.image(Files.readAllBytes(dir.resolve("parameters.bin")),
            Files.readAllBytes(dir.resolve("bindings.bin")));
        var goal=copy(old);goal[4][1]=15;
        var full=new Bus(old);
        full.state[5]=1;
        var pei=new Bus(old);pei.state[5]=1;
        pei.peiRun=1;reject(pei,null,goal,"PEI_PRESENT");pei.peiRun=0;
        pei.peiPointer=1;reject(pei,old,goal,"PEI_PRESENT");pei.peiPointer=0;
        pei.peiId[4]=1;reject(pei,null,goal,"PEI_PRESENT");
        pei.peiId=new byte[4];reject(pei,null,goal,"PEI_PRESENT");
        pei.state[5]=2;reject(pei,null,goal,"PEI_PRESENT");
        full.ram[3][2]^=4; // inconsistent old links are irrelevant to a full replacement
        check(full.run(null,goal) && full.unloads==4 && full.reads==0 && Arrays.deepEquals(full.ram,goal));
        var partial=new Bus(old);
        check(partial.run(old,goal) && partial.writes==1 && partial.unloads==1 && partial.bytes==2);
        check(Arrays.deepEquals(partial.ram,goal));
        check(partial.controls==4 && partial.delay==160);
        var slow=new Bus(old);slow.slowState=true;
        check(slow.run(old,goal) && slow.delay>partial.delay && slow.writes==1 && slow.controls==4);
        check(Arrays.deepEquals(slow.ram,goal));
        var gaps=copy(old);gaps[4][1]=15;gaps[4][6]^=1;gaps[4][11]^=2;
        var batch=new Bus(old);
        check(batch.run(old,gaps) && batch.reads==2 && batch.writes==3);
        check(Arrays.deepEquals(batch.ram,gaps));
        var conflict=new Bus(old);conflict.ram[4][6]^=4;
        reject(conflict,old,gaps,"STALE_WRITE");
        var sleeps=new ArrayList<Long>();
        PirCommission.awaitPartialRestart(()->true,sleeps::add);
        check(sleeps.equals(List.of(3000L)));
        sleeps.clear();
        PirCommission.awaitPartialRestart(()->false,sleeps::add);
        check(sleeps.size()==2 && sleeps.get(0)==3000 && sleeps.get(1)>0 && sleeps.get(1)<=6000);
        sleeps.clear();
        PirCommission.awaitPartialRestart(()->{throw new tuwien.auto.calimero.KNXTimeoutException("boot");},sleeps::add);
        check(sleeps.size()==2);
        System.out.println("ADAPTIVE_PASS slow PID5, sparse updates, conflict, early ready, slow boot, timeout");
        var same=new Bus(old);
        check(!same.run(old,old) && same.bytes==0 && same.commits==0);
        var stale=new Bus(old);stale.control[4][6]^=1;
        reject(stale,old,goal,"STALE_MCB");
        var changed=new Bus(old);changed.ram[4][1]^=1;
        reject(changed,old,goal,"STALE_WRITE");
        var growth=copy(old);
        growth[1]=new byte[]{0,2,0,1,0,2};
        growth[2]=new byte[]{0,2,0,1,0,1,0,2,0,1};
        var groups=new Bus(old);
        check(groups.run(old,growth) && groups.unloads==3 && groups.bytes<60 && Arrays.deepEquals(groups.ram,growth));
        // A single request straddles the old length and the new region. Every
        // active byte must still match, including bytes between changes.
        var extend=new Bus(old);
        var longer=Arrays.copyOf(old[1],30);
        longer[1]=14;
        var span=PirPartial.compareSpan(extend,1,old[1],longer,()->{});
        check(extend.reads==3 && extend.bytes==29 && span.length==30);
        check(Arrays.equals(span,0,old[1].length,old[1],0,old[1].length));
        for(int at=old[1].length;at<span.length;at++)check(span[at]==(byte)0xa5);
        var badPrefix=new Bus(old);badPrefix.ram[1][3]^=1;
        reject(badPrefix,old,growth,"STALE_WRITE");
        var staleTable=new Bus(old);staleTable.control[3][7]^=1;
        reject(staleTable,old,growth,"STALE_MCB");
        var staleNoOp=new Bus(old);staleNoOp.control[2][7]^=1;
        reject(staleNoOp,old,old,"STALE_MCB");
        System.out.println("EXTENSION_PASS merged reads, stale prefix, stale table, unchanged CRC gate");
        var shrink=new Bus(growth);
        check(shrink.run(growth,old) && shrink.bytes<20 && Arrays.deepEquals(shrink.ram,old));
        var cancelled=new Bus(old);
        try{PirCommission.transfer(cancelled,old,goal,()->{},()->{throw new java.util.concurrent.CancellationException();});
            throw new AssertionError();}
        catch(java.util.concurrent.CancellationException e){check(cancelled.unloads==0 && cancelled.writes==0);}
        System.out.println("FAST_COMMISSION_PASS full prior memory=0, P2 transfer reads="+partial.bytes+" B, same=0, stale, growth, shrink, cancel");
    }
}
