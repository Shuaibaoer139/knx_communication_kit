import java.util.*;
import java.nio.file.*;

/** Relative-memory application and group partial loads for the verified 07B0 profile. */
final class PirPartial {
    private PirPartial() {}
    static Set<Integer> select(PirApplicationLoad.Bus bus,byte[][] old,byte[][] target)throws Exception {
        Set<Integer> result=new LinkedHashSet<>();
        for(int i=1;i<=4;i++){
            byte[] mcb=bus.prop(i,27);
            PirApplicationLoad.check(mcb.length==8 && PirApplicationLoad.number(bus.prop(i,5))==1,"BAD_STATE "+i);
            boolean changed=!Arrays.equals(old[i],target[i]);
            boolean stale=!Arrays.equals(mcb,PirApplicationLoad.control(old[i]));
            if(changed||stale) {
                PirApplicationLoad.log("PARTIAL_PLAN "+i+" data="+changed+" crcRefresh="+stale);
                if(i==4)result.add(4);
                else result.addAll(List.of(1,2,3));
            }
        }
        return result;
    }
    // One preflight read per changed window. The active prefix must still match;
    // bytes past the old table end are learned from this same response.
    static byte[] compareSpan(PirApplicationLoad.Bus bus,int idx,byte[] old,byte[] target,Runnable cancel)throws Exception {
        byte[] span=Arrays.copyOf(old,target.length);
        int common=Math.min(old.length,target.length);
        for(int pos=0;pos<target.length;){
            if(pos<common && old[pos]==target[pos]){pos++;continue;}
            int end=Math.min(pos+12,target.length);
            while(end>pos && end<=common && old[end-1]==target[end-1])end--;
            cancel.run();
            byte[] actual=bus.read(idx,pos,end-pos);
            PirApplicationLoad.check(actual!=null && actual.length==end-pos,"SHORT_READ");
            int known=Math.max(0,Math.min(end,common)-pos);
            if(known>0)PirApplicationLoad.check(Arrays.equals(actual,0,known,old,pos,pos+known),"STALE_WRITE");
            System.arraycopy(actual,0,span,pos,actual.length);
            pos=end;
        }
        return span;
    }
    static int writeChanges(PirApplicationLoad.Bus bus,int idx,byte[] before,byte[] target,Runnable cancel)throws Exception {
        return changes(bus,idx,before,target,cancel,true);
    }
    static int changes(PirApplicationLoad.Bus bus,int idx,byte[] before,byte[] target,Runnable cancel,boolean verify)throws Exception {
        int count=0,checkedUntil=0;
        PirApplicationLoad.check(before.length==target.length,"SEGMENT_SIZE");
        for(int start=0;start<target.length;){
            if(target[start]==before[start]){start++;continue;}
            int end=start+1;
            while(end<target.length && end-start<12 && target[end]!=before[end])end++;
            cancel.run();
            byte[] values=Arrays.copyOfRange(target,start,end);
            if(end>checkedUntil){
                // Batch nearby comparisons into one 12-byte read. The writes below
                // still contain only changed bytes, never the intervening data.
                int limit=end;
                if(!verify){
                    limit=Math.min(start+12,target.length);
                    while(limit>end && target[limit-1]==before[limit-1])limit--;
                }
                PirApplicationLoad.check(Arrays.equals(bus.read(idx,start,limit-start),
                    Arrays.copyOfRange(before,start,limit)),"STALE_WRITE");
                checkedUntil=limit;
            }
            bus.write(idx,start,values);
            if(verify)PirApplicationLoad.check(Arrays.equals(bus.read(idx,start,end-start),values),"PARTIAL_WRITE_VERIFY");
            PirApplicationLoad.log("PARTIAL_WRITE "+idx+" offset="+start+" bytes="+values.length+
                " address="+String.format(Locale.ROOT,"0x%04X",PirApplicationLoad.BASE[idx]+start)+
                " before="+PirApplicationLoad.HEX.formatHex(before,start,end)+" after="+PirApplicationLoad.HEX.formatHex(values));
            count+=values.length;
            System.out.println("COMMISSION|BLOCK|WRITE|"+idx+"|"+count);
            start=end;
        }
        return count;
    }
    static void load(PirApplicationLoad.Bus bus,byte[][] old,byte[][] target,Set<Integer> ids,Runnable cancel)throws Exception {
        byte[][] spans=prepare(bus,old,target,ids,null);
        apply(bus,spans,target,ids,cancel);
    }
    static byte[][] prepare(PirApplicationLoad.Bus bus,byte[][] old,byte[][] target,Set<Integer> ids,Path session)throws Exception {
        PirApplicationLoad.check(!ids.isEmpty() && Set.of(1,2,3,4).containsAll(ids),"NO_PARTIAL_SEGMENT");
        PirApplicationLoad.check((ids.contains(1)==ids.contains(2)) && (ids.contains(2)==ids.contains(3)),"INCOMPLETE_TABLE_SET");
        byte[][] spans=new byte[5][];
        PirApplicationLoad.identity(bus);
        for(int i=1;i<=4;i++){
            if(!ids.contains(i))PirApplicationLoad.check(Arrays.equals(old[i],target[i]),"UNPLANNED_SEGMENT");
            spans[i]=PirApplicationLoad.readAll(bus,i,Math.max(old[i].length,target[i].length));
            PirApplicationLoad.check(Arrays.equals(spans[i],0,old[i].length,old[i],0,old[i].length),"BASELINE_CHANGED "+i);
            if(session!=null && i<=2)
                PirApplicationLoad.check(Arrays.equals(spans[i],Files.readAllBytes(session.resolve("span"+i+".bin"))),"TABLE_CHANGED "+i);
        }
        // Nothing may be unloaded until the original snapshot and all control records still match.
        for(int i=1;i<=4;i++){
            PirApplicationLoad.check(PirApplicationLoad.number(bus.prop(i,5))==1,"PARTIAL_STATE_CHANGED "+i);
            if(session!=null)
                PirApplicationLoad.check(Arrays.equals(bus.prop(i,27),Files.readAllBytes(session.resolve("mcb"+i+".bin"))),"PARTIAL_STATE_CHANGED "+i);
        }
        if(session!=null)PirApplicationLoad.check(PirApplicationLoad.number(bus.prop(4,6))==1,"PARTIAL_STATE_CHANGED run");
        return spans;
    }
    static void apply(PirApplicationLoad.Bus bus,byte[][] spans,byte[][] target,Set<Integer> ids,Runnable cancel)throws Exception {
        apply(bus,spans,target,ids,cancel,()->{});
    }
    static void apply(PirApplicationLoad.Bus bus,byte[][] spans,byte[][] target,Set<Integer> ids,Runnable cancel,
                      PirApplicationLoad.BeforeUnload first)throws Exception {
        apply(bus,spans,target,ids,cancel,first,false);
    }
    static void apply(PirApplicationLoad.Bus bus,byte[][] spans,byte[][] target,Set<Integer> ids,Runnable cancel,
                      PirApplicationLoad.BeforeUnload first,boolean checkedBlocks)throws Exception {
        PirApplicationLoad.unload(bus,cancel,ids,first,checkedBlocks);
        for(int i:new int[]{4,3,1,2}){
            if(!ids.contains(i))continue;
            cancel.run();
            PirApplicationLoad.send(bus,i,1,0,2,true,checkedBlocks);
            PirApplicationLoad.send(bus,i,3,target[i].length,2,false,checkedBlocks);
            PirApplicationLoad.check(PirApplicationLoad.number(bus.prop(i,7))==PirApplicationLoad.BASE[i],"POINTER_CHANGED "+i);
        }
        int count=0;
        for(int i:new int[]{4,3,2,1}){
            if(!ids.contains(i))continue;
            cancel.run();
            if(checkedBlocks){
                // The normal path checks the old bytes before writing and validates the MCB at commit.
                count+=changes(bus,i,spans[i],target[i],cancel,false);
                continue;
            }
            byte[] retained=PirApplicationLoad.readAll(bus,i,target[i].length);
            PirApplicationLoad.check(Arrays.equals(retained,0,retained.length,spans[i],0,retained.length),"PRESERVE_MISMATCH "+i);
            count+=writeChanges(bus,i,retained,target[i],cancel);
            PirApplicationLoad.check(Arrays.equals(PirApplicationLoad.readAll(bus,i,target[i].length),target[i]),"PARTIAL_VERIFY "+i);
        }
        for(int i:new int[]{4,3,2,1}){
            if(!ids.contains(i))continue;
            cancel.run();
            PirApplicationLoad.send(bus,i,2,0,1,true,checkedBlocks);
            byte[] mcb=bus.prop(i,27);
            byte[] expected=PirApplicationLoad.control(target[i]);
            if(checkedBlocks && !Arrays.equals(expected,mcb)){
                bus.pause(i==4?600:200);
                mcb=bus.prop(i,27);
            }
            PirApplicationLoad.check(Arrays.equals(expected,mcb),"PARTIAL_CRC "+i);
            PirApplicationLoad.log("PARTIAL_MCB "+i+" "+PirApplicationLoad.HEX.formatHex(mcb));
        }
        PirApplicationLoad.log("PARTIAL_BYTES "+count);
    }
}
