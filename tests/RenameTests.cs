using System;
using BimTd.Core;
class RenameTests {
    static void Require(bool value,string label){if(!value)throw new Exception(label);}
    static RenameChange Change(string id,string before,string after){return new RenameChange{viewId=id,expectedName=before,newName=after};}
    static bool Rejects(RenameChange[] changes){try{RenameRules.Validate(changes);return false;}catch(ArgumentException){return true;}}
    static void Main(){
        var omitted=JsonCodec.Read<BridgeRequest>("{\"id\":\"x\",\"operation\":\"rename_floor_plans\"}");
        Require(omitted.dryRun != false,"Missing dryRun must never authorize writes");
        RenameRules.Validate(new[]{Change("123","MẶT BẰNG TẦNG 01","FLOOR PLAN LEVEL 01"),Change("124","TẦNG HẦM 2","BASEMENT 2")});
        Require(Rejects(new[]{Change("123","TẦNG 01","LEVEL 1")}),"Leading zeros preserved");
        Require(Rejects(new[]{Change("123","TẦNG 1","LEVEL 2")}),"Floor number preserved");
        Require(Rejects(new[]{Change("123","TẦNG 1","LEVEL 1"),Change("123","TẦNG 2","LEVEL 2")}),"No duplicate IDs");
        Require(Rejects(new[]{Change("123","TẦNG 1","LEVEL 1"),Change("124","MB 1","level 1")}),"No case-insensitive duplicate names");
        Require(Rejects(new[]{Change("abc","TẦNG 1","LEVEL 1")}),"Strict numeric IDs");
        Require(Rejects(new[]{Change("123","TẦNG 1"," LEVEL 1")}),"No accidental leading spaces");
        Console.WriteLine("PASS Rename rules: floor numbers, leading zeros, IDs, duplicate names, whitespace");
    }
}
