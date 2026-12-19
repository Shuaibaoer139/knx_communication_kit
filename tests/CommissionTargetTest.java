import java.util.*;
import java.util.concurrent.CancellationException;
import tuwien.auto.calimero.IndividualAddress;

public class CommissionTargetTest {
    static final IndividualAddress target=PirCommission.TARGET,other=new IndividualAddress(1,1,7);
    static class Fake implements PirCommission.Line {
        IndividualAddress actual=target;
        String profile=PirCommission.PROFILE;
        boolean active,conflict,multiple,lost,changed,failed,duplicate;
        int rounds,pressAt=1,assigns,on,off;
        public String profile(IndividualAddress a){
            if(conflict && a.equals(target))return "OTHER";
            if(!actual.equals(a))return null;
            return changed && on>0?"OTHER":profile;
        }
        public boolean mode(IndividualAddress a){return a.equals(actual)&&active;}
        public void mode(IndividualAddress a,boolean value){
            check(a.equals(target) && a.equals(actual) && !conflict,"wrong mode write");
            active=value;if(value)on++;else off++;
        }
        public IndividualAddress[] keys(){
            if(multiple || (duplicate && active))return new IndividualAddress[]{target,other};
            if(lost && on>0)return new IndividualAddress[0];
            return active?new IndividualAddress[]{actual}:new IndividualAddress[0];
        }
        public void assign(IndividualAddress address){
            check(address.equals(target)&&!conflict&&active&&actual.equals(other),"wrong assignment");
            assigns++;if(!failed)actual=address;
        }
        public void pause(){if(++rounds==pressAt)active=true;}
        void select(boolean part)throws Exception{PirCommission.select(this,part,()->{},()->rounds<4);}
    }
    static void check(boolean ok,String message){if(!ok)throw new AssertionError(message);}
    static void reject(Fake f,boolean partial,String expected)throws Exception{
        try{f.select(partial);throw new AssertionError("accepted "+expected);}
        catch(IllegalStateException ex){check(ex.getMessage().equals(expected),ex.getMessage());}
        check(f.assigns==0 && f.on==0 && f.off==0,"unexpected mutation: "+expected);
    }
    public static void main(String[] args)throws Exception{
        var auto=new Fake();auto.select(false);
        check(auto.on==1 && auto.off==1 && !auto.active && auto.assigns==0,"automatic key");
        var pressed=new Fake();pressed.active=true;pressed.select(false);
        check(pressed.on==0 && pressed.off==1 && !pressed.active && pressed.assigns==0,"already pressed");
        var manual=new Fake();manual.actual=other;manual.pressAt=2;manual.select(false);
        check(manual.rounds==2 && manual.assigns==1 && manual.on==0 && !manual.active && manual.actual.equals(target),"manual key on other IA");
        var wrong=new Fake();wrong.actual=other;wrong.profile="OTHER";reject(wrong,false,"WRONG_TARGET");
        var occupied=new Fake();occupied.actual=other;occupied.conflict=true;reject(occupied,false,"TARGET_OCCUPIED");
        var group=new Fake();group.multiple=true;reject(group,false,"MULTIPLE_PROGRAMMING");
        var missing=new Fake();missing.actual=other;missing.pressAt=12;reject(missing,false,"KEY_TIMEOUT");
        var stale=new Fake();stale.actual=other;stale.active=true;reject(stale,false,"KEY_TIMEOUT");
        var fresh=new Fake(){public void pause(){rounds++;active=rounds>=2;}};fresh.actual=other;fresh.active=true;fresh.select(false);
        check(fresh.assigns==1 && fresh.rounds==2,"separate key press after release");
        var cancelled=new Fake();cancelled.actual=other;
        try{
            PirCommission.select(cancelled,false,()->{if(cancelled.rounds>0)throw new CancellationException();},()->true);
            throw new AssertionError("cancel ignored");
        }catch(CancellationException ok){check(cancelled.assigns==0 && cancelled.on==0,"mutation after cancel");}
        var lost=new Fake();lost.lost=true;
        try{lost.select(false);throw new AssertionError("lost");}
        catch(IllegalStateException ok){check(!lost.active && lost.off==1 && lost.assigns==0,"automatic mode not restored");}
        var changed=new Fake();changed.changed=true;
        try{changed.select(false);throw new AssertionError("changed");}
        catch(IllegalStateException ok){check(changed.off==0 && changed.assigns==0,"mutated swapped target");}
        var failed=new Fake();failed.actual=other;failed.failed=true;
        try{failed.select(false);throw new AssertionError("assignment unconfirmed");}
        catch(IllegalStateException ok){check(failed.assigns==1 && failed.off==0,"duplicate attempt");}
        var partial=new Fake();partial.select(true);
        check(partial.on==0 && partial.off==0 && partial.assigns==0,"partial changed target");
        partial.actual=other;reject(partial,true,"WRONG_TARGET");
        var invalid=new Fake();invalid.profile="OTHER";reject(invalid,false,"WRONG_TARGET");
        int[] attempts={0};
        check(PirCommission.retryRead("PROFILE",()->{
            if(++attempts[0]==1)throw new tuwien.auto.calimero.KNXTimeoutException("property timeout");
            return PirCommission.PROFILE;
        }).equals(PirCommission.PROFILE) && attempts[0]==2,"transient read timeout");
        attempts[0]=0;
        try{
            PirCommission.retryRead("PROFILE",()->{attempts[0]++;throw new tuwien.auto.calimero.KNXTimeoutException("persistent");});
            throw new AssertionError("timeout ignored");
        }catch(IllegalStateException ex){check(ex.getMessage().equals("READ_TIMEOUT_PROFILE") && attempts[0]==2,"retry count");}
        attempts[0]=0;
        try{
            PirCommission.retryRead("PROFILE",()->{attempts[0]++;throw new IllegalStateException("LAYOUT");});
            throw new AssertionError("mismatch ignored");
        }catch(IllegalStateException ex){check(ex.getMessage().equals("LAYOUT") && attempts[0]==1,"mismatch retried");}
        System.out.println("TARGET_GATE_PASS 19 isolated simulated scenarios");
    }
}
