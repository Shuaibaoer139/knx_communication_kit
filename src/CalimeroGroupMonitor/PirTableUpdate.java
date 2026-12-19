import java.nio.file.*;
import java.util.*;
import tuwien.auto.calimero.mgmt.*;

/** PIR System B: only existing objects, only their communication-enable bit can change. */
final class PirTableUpdate {
    static final int[] base={0x1002,0x157c,0x206e};
    static final int[] cap={700,700,276};
    static final int[] stride={2,4,2};
    static final int CHUNK=12;
    static final class Image {
        final byte[][] data=new byte[3][];
        final int[] n=new int[3];
        int firstGroup;
        Image(byte[] packed) {
            int off=0;
            for(int k=0;k<3;k++) {
                check(off+2<=packed.length,"MISSING_HEADER");
                n[k]=word(packed,off);
                check(n[k]<=cap[k],"INVALID_COUNT");
                int end=off+2+n[k]*stride[k];
                check(end<=packed.length,"INVALID_LENGTH");
                data[k]=Arrays.copyOfRange(packed,off,end);
                off=end;
            }
            check(n[2]==276 && off==packed.length,"UNEXPECTED_COT");
            int previous=0;
            for(int i=1;i<=n[0];i++){
                int ga=word(data[0],i*2);
                check(ga>previous,"INVALID_GA_ORDER");previous=ga;
            }
            Set<Integer> seen=new HashSet<>();
            boolean[] used=new boolean[277];
            for(int i=0;i<n[1];i++){
                int idx=word(data[1],2+i*4),co=word(data[1],4+i*4);
                check(idx>0 && idx<=n[0] && co>0 && co<=276,"LINK_RANGE");
                check(seen.add(co*1024+idx),"DUPLICATE_LINK");
                used[co]=true;
                if(co==1 && firstGroup==0)firstGroup=word(data[0],idx*2);
            }
            for(int co=1;co<=276;co++)check(used[co]==((data[2][co*2]&4)!=0),"COT_LINK_MISMATCH");
        }
    }

    static void check(boolean ok,String m){PirParameters.check(ok,m);}
    static int word(byte[] bytes,int p){return PirBindings.word(bytes,p);}
    static void validate(Image before, Image next) {
        for(int i=2;i<before.data[2].length;i++) {
            if(before.data[2][i]==next.data[2][i]) continue;
            check((i&1)==0 && (before.data[2][i]^next.data[2][i])==4 && (before.data[2][i]&0xfb)!=0,"CHANGED_OBJECT_LAYOUT");
        }
    }
    static byte[] read(ManagementClient mc, Destination d, int k, int length) throws Exception {
        check(length>=2 && length<=2+stride[k]*cap[k],"BAD_SPAN");
        byte[] result=new byte[length];
        for(int p=0;p<length;p+=CHUNK){
            int count=Math.min(CHUNK,length-p);
            byte[] actual=mc.readMemory(d,base[k]+p,count);
            check(actual!=null && actual.length==count,"SHORT_TABLE_READ");
            System.arraycopy(actual,0,result,p,count);
        }
        return result;
    }

    static byte[][] backup(ManagementClient mc,Image current,Image next,Path directory) throws Exception {
        validate(current,next);
        Files.createDirectories(directory);
        byte[][] old=new byte[3][];
        try(Destination d=mc.createDestination(PirCycleTrial.TARGET,true)){
            for(int k=0;k<3;k++){
                old[k]=read(mc,d,k,Math.max(current.data[k].length,next.data[k].length));
                check(Arrays.equals(current.data[k],Arrays.copyOf(old[k],current.data[k].length)),"STALE_TABLE");
                Files.write(directory.resolve("table-"+(k+1)+".bin"),old[k],StandardOpenOption.CREATE_NEW);
            }
        }
        return old;
    }

    static void put(ManagementClient mc,Destination d,int k,int start,byte[] value) throws Exception {
        check(start>=0 && start+value.length<=2+stride[k]*cap[k] && value.length>0 && value.length<=CHUNK,"BAD_WRITE_SIZE");
        PirBindings.log("TABLE_WRITE "+(k+1)+" offset="+start+" bytes="+value.length);
        mc.writeMemory(d,base[k]+start,value);
        Thread.sleep(150);
        check(Arrays.equals(value,mc.readMemory(d,base[k]+start,value.length)),"TABLE_READBACK");
    }

    static void chunks(ManagementClient mc,Destination d,int k,byte[] current,byte[] next,int from) throws Exception {
        for(int p=from;p<next.length;p+=CHUNK) {
            int end=Math.min(p+CHUNK,next.length);
            if(Arrays.equals(current,p,end,next,p,end))continue;
            check(Arrays.equals(Arrays.copyOfRange(current,p,end),mc.readMemory(d,base[k]+p,end-p)),"STALE_TRANSFER");
            put(mc,d,k,p,Arrays.copyOfRange(next,p,end));
        }
    }

    static void commit(ManagementClient mc,byte[][] src,byte[][] dst) throws Exception {
        for(int k=0;k<3;k++)check(src[k].length==dst[k].length,"SPAN_SIZE");
        try(Destination d=mc.createDestination(PirCycleTrial.TARGET,true)){
            for(int k=0;k<3;k++)check(Arrays.equals(read(mc,d,k,src[k].length),src[k]),"STALE_TRANSFER");
            // Hide associations while indices move. Keep an exact backup of unused tail bytes.
            if(word(src[1],0)>0)put(mc,d,1,0,new byte[]{0,0});
            chunks(mc,d,0,src[0],dst[0],2);
            if(word(src[0],0)!=word(dst[0],0))put(mc,d,0,0,Arrays.copyOf(dst[0],2));
            chunks(mc,d,2,src[2],dst[2],2);
            chunks(mc,d,1,src[1],dst[1],2);
            if(word(dst[1],0)>0)put(mc,d,1,0,Arrays.copyOf(dst[1],2));
            for(int k=0;k<3;k++)check(Arrays.equals(read(mc,d,k,dst[k].length),dst[k]),"VERIFY_WHOLE_TABLE");
        }
        PirBindings.traffic.clear();
    }
    static byte[][] merge(byte[][] orig,Image next) {
        byte[][] out=new byte[3][];
        for(int k=0;k<3;k++){
            out[k]=orig[k].clone();
            System.arraycopy(next.data[k],0,out[k],0,next.data[k].length);
        }
        return out;
    }

    static byte[][] knownIntermediate(ManagementClient mc,byte[][] src,byte[][] dst) throws Exception {
        byte[][] now=new byte[3][];
        try(Destination d=mc.createDestination(PirCycleTrial.TARGET,true)){
            for(int k=0;k<3;k++){
                now[k]=read(mc,d,k,src[k].length);
                for(int i=0;i<now[k].length;i++)
                    check(now[k][i]==src[k][i] || now[k][i]==dst[k][i] || (k==1 && i<2 && now[k][i]==0),"UNKNOWN_STATE");
            }
        }
        return now;
    }

    static void download(ManagementClient mc,String prefix,String id,byte[] old,byte[] next) throws Exception {
        Image a=new Image(old),b=new Image(next);
        check(!Arrays.equals(old,next),"NO_CHANGE");
        byte[][] src=backup(mc,a,b,Path.of(prefix+".spans")),dst=merge(src,b);
        check(PirParameters.identify(mc).equals(id),"STALE_PROFILE");
        try {
            commit(mc,src,dst);
            check(Arrays.equals(PirParameters.tables(mc),next),"TABLE_VERIFY_FAILED");
            String after=PirParameters.identify(mc);
            check(after.startsWith(id.substring(0,id.indexOf("|ga="))) &&
                after.endsWith(id.substring(id.indexOf("|params="))),"DEVICE_CHANGED");
        } catch (Exception failure) {
            // Recover only if the exact previously identified device still responds
            // and every affected byte belongs to this transaction's old/new states.
            String current=PirParameters.identify(mc);
            check(current.startsWith(id.substring(0,id.indexOf("|ga="))) &&
                current.endsWith(id.substring(id.indexOf("|params="))),"DEVICE_CHANGED");
            byte[][] now=knownIntermediate(mc,src,dst);
            if(!Arrays.deepEquals(now,src))commit(mc,now,src);
            check(Arrays.equals(old,PirParameters.tables(mc)) && PirParameters.identify(mc).equals(id),"RECOVERY_FAILED");
            PirBindings.log("BASELINE_RECOVERED");
            throw failure;
        }
    }
    static void aliasTrial(ManagementClient mc,Path folder) throws Exception {
        String id=PirParameters.identify(mc);
        check(PirCycleTrial.BASE.equals(id),"BASELINE_CHANGED");
        byte[] before=PirParameters.tables(mc);
        check(before.length==564 && word(before,0)==1 && word(before,2)==1 && word(before,4)==1
            && word(before,6)==1 && word(before,8)==1 && word(before,10)==276,"UNEXPECTED_LINKS");
        byte[] after=new byte[570];
        byte[] header={0,2,0,1,0,2,0,2,0,2,0,1,0,1,0,1};
        System.arraycopy(header,0,after,0,header.length);
        System.arraycopy(before,10,after,16,554);
        Image a=new Image(before),b=new Image(after);
        byte[][] src=backup(mc,a,b,folder),dst=merge(src,b);
        Files.write(folder.resolve("original.tables"),before,StandardOpenOption.CREATE_NEW);
        Files.write(folder.resolve("alias.tables"),after,StandardOpenOption.CREATE_NEW);
        try{
            commit(mc,src,dst);
            check(Arrays.equals(after,PirParameters.tables(mc)),"ALIAS_MISMATCH");
            PirBindings.log("ALIAS_TABLES_OK");
            PirBindings.verifyTraffic(2,1,30);
        }finally {
            String live=PirParameters.identify(mc);
            check(live.startsWith(id.substring(0,id.indexOf("|ga="))) &&
                live.endsWith(id.substring(id.indexOf("|objects="))),"DEVICE_CHANGED");
            byte[][] now=knownIntermediate(mc,src,dst);
            if(!Arrays.deepEquals(now,src))commit(mc,now,src);
            byte[] back=PirParameters.tables(mc);
            check(Arrays.equals(back,before) && PirParameters.identify(mc).equals(id),"RESTORE_FAILED");
            Files.write(folder.resolve("restored.tables"),back,StandardOpenOption.CREATE_NEW);
            PirBindings.log("ALIAS_RESTORED");
            PirBindings.verifyTraffic(1,2,30);
        }
        PirBindings.log("ALIAS_PASS");
    }
}
