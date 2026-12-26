using System;
using System.Collections.Generic;
using BimTd.Revit;

internal static class PatternDefinitionTests
{
    static int checks;
    static PatternDefinition D(string id, string name, string group) { return new PatternDefinition { Id=id, Name=name, ClassKey="fill", Group=group }; }
    static PatternRename R(PatternDefinition d, string name) { return new PatternRename { Id=d.Id, ExpectedName=d.Name, ClassKey=d.ClassKey, Group=d.Group, NewName=name }; }
    static void Check(bool value, string name) { checks++; if (!value) throw new Exception(name); }
    public static int Main()
    {
        Check(PatternDefinitionPolicy.IsClass("style"),"Line Styles class supported");
        var a=D("1","A","Drafting"); var b=D("2","B","Drafting"); var m=D("3","A","Model");
        var all=new List<PatternDefinition> {a,b,m};
        b.InUse=true;
        Check(PatternDefinitionPolicy.ValidateDelete(all,new[]{a,D("2","B","Drafting")}).Contains("in use"),"Live usage blocks a stale mixed selection");
        b.InUse=false;
        Check(PatternDefinitionPolicy.ValidateRename(all,new [] {R(a,"B"),R(b,"A")})==null,"swap allowed");
        Check(PatternDefinitionPolicy.ValidateRename(all,new [] {R(b,"a")})!=null,"case insensitive collision");
        Check(PatternDefinitionPolicy.ValidateRename(all,new [] {R(m,"B")})==null,"groups independent");
        Check(PatternDefinitionPolicy.ValidateRename(all,new [] {R(a," ")})!=null,"empty rejected");
        Check(PatternDefinitionPolicy.ValidateRename(all,new [] {R(a,"Bad?Name")})!=null,"invalid characters rejected");
        var tile = D("470440", "ARD-G\u1EA0CH 1:1", "Drafting");
        var concrete = D("470372", "ARD-BTCT TL 1:1", "Drafting");
        var fillPatterns = new[] { tile, concrete };
        Check(PatternDefinitionPolicy.ValidateRename(fillPatterns, new[] { R(tile, "BTD-G\u1EA0CH 1:1"), R(concrete, "BTD-BTCT TL 1:1") }) == null,
            "Changing a prefix preserves colons and accents in Drafting fill pattern names");
        Check(PatternDefinitionPolicy.ValidateRename(fillPatterns, new[] { R(tile, "BTD-G\u1EA0CH 1:1"), R(concrete, concrete.Name) }) == null,
            "An unchanged name with a colon must not block other rows in the batch");
        Check(PatternDefinitionPolicy.ValidateRename(fillPatterns, new[] { R(tile, concrete.Name) }) != null,
            "A fill pattern name with a colon must still be unique within its target");
        var stale=R(a,"C"); stale.ExpectedName="old";
        Check(PatternDefinitionPolicy.ValidateRename(all,new [] {stale})!=null,"stale name rejected");
        stale=R(a,"C"); stale.ClassKey="line";
        Check(PatternDefinitionPolicy.ValidateRename(all,new [] {stale})!=null,"wrong class rejected");
        stale=R(a,"C"); stale.Group="Model";
        Check(PatternDefinitionPolicy.ValidateRename(all,new [] {stale})!=null,"wrong group rejected");
        Check(PatternDefinitionPolicy.ValidateRename(all,new [] {R(a,"C"),R(a,"D")})!=null,"duplicate IDs rejected");
        Check(PatternDefinitionPolicy.ValidateRename(all,new [] {R(D("999","X","Drafting"),"Y")})!=null,"unknown ID rejected");
        Check(PatternDefinitionPolicy.ValidateRename(all,new [] {R(a,"A")})==null,"unchanged allowed");
        Check(PatternDefinitionPolicy.ValidateRename(all,new [] {R(a,"a")})==null,"case-only rename allowed");
        Check(PatternDefinitionPolicy.ValidateRename(all,new [] {R(a,"C"),R(b,"c")})!=null,"duplicate final batch names rejected");
        var line=D("4","C","Drafting"); line.ClassKey="line"; all.Add(line);
        Check(PatternDefinitionPolicy.ValidateRename(all, new[] { R(line, "Bad:Name") }) != null,
            "The colon exception must apply only to fill patterns");
        Check(PatternDefinitionPolicy.ValidateRename(all,new [] {R(a,"C")})==null,"classes independent");
        a.Protected=true;
        Check(PatternDefinitionPolicy.ValidateRename(all,new [] {R(a,"C")})!=null,"protected rename rejected");
        Check(PatternDefinitionPolicy.ValidateDelete(all,new [] {a})!=null,"protected delete rejected");
        Check(PatternDefinitionPolicy.ValidateDelete(all,new [] {D("1","A","Drafting")})!=null,"caller cannot clear protection");
        a.Protected=false;
        Check(PatternDefinitionPolicy.ValidateDelete(all,new [] {D("1","old","Drafting")})!=null,"stale delete rejected");
        Check(PatternDefinitionPolicy.ValidateDelete(all,new [] {b})==null,"valid delete");
        Check(PatternDefinitionPolicy.ValidateDelete(all,new [] {b,b})!=null,"duplicate delete rejected");
        Check(PatternDefinitionPolicy.ValidateDelete(all,new [] {D("999","A","Drafting")})!=null,"unknown delete rejected");
        Check(PatternDefinitionPolicy.ValidateDelete(all,new [] {D("1","A","Model")})!=null,"stale delete group rejected");
        Check(PatternDefinitionPolicy.ValidateDelete(all,new PatternDefinition[0])!=null,"empty delete rejected");
        Check(PatternDefinitionPolicy.ValidateDeletedIds(new [] {"1"},new [] {"1","9"})!=null,"dependent deletion rejected");
        Check(PatternDefinitionPolicy.ValidateDeletedIds(new [] {"1"},new [] {"1"})==null,"exact deletion allowed");
        Check(PatternDefinitionPolicy.ValidateDeletedIds(new [] {"1","2"},new [] {"1"})!=null,"missing deletion rejected");
        var style=D("5","Custom Style","Line Styles"); style.ClassKey="style"; all.Add(style);
        var otherStyle=D("6","Other Style","Line Styles"); otherStyle.ClassKey="style"; all.Add(otherStyle);
        all.Add(D("80","Horizontal - 100mm","Drafting")); all.Add(D("81","horizontal - 100mm","Drafting"));
        Check(PatternDefinitionPolicy.ValidateRename(all,new [] {R(style,"AA_Custom Style")})==null,"unrelated pre-existing duplicate Fill Pattern names do not block style rename");
        Check(PatternDefinitionPolicy.ValidateRename(all,new [] {R(b,"Brand New")})==null,"pre-existing duplicate names do not block a different target in their own group");
        Check(PatternDefinitionPolicy.ValidateRename(all,new [] {R(b,"HORIZONTAL - 100MM")})!=null,"a changed name still cannot collide with existing duplicates");
        Check(PatternDefinitionPolicy.ValidateRename(all,new [] {R(style,"C")})==null,"style and pattern names independent");
        Check(PatternDefinitionPolicy.ValidateRename(all,new [] {R(style,"Other Style")})!=null,"style names unique");
        Check(PatternDefinitionPolicy.ValidateRename(all,new [] {R(style,"Other Style"),R(otherStyle,"Custom Style")})==null,"style swap allowed");
        var systemStyle=D("-2000051","<Thin Lines>","Line Styles"); systemStyle.ClassKey="style"; all.Add(systemStyle);
        Check(PatternDefinitionPolicy.ValidateRename(all,new [] {R(systemStyle,"Custom")})!=null,"negative system style rename protected even without flag");
        Check(PatternDefinitionPolicy.ValidateDelete(all,new [] {systemStyle})!=null,"negative system style delete protected even without flag");
        var bracketStyle=D("7","<System Style>","Line Styles"); bracketStyle.ClassKey="style"; all.Add(bracketStyle);
        Check(PatternDefinitionPolicy.ValidateRename(all,new [] {R(bracketStyle,"Custom")})!=null,"bracketed system style rename protected");
        Check(PatternDefinitionPolicy.ValidateDelete(all,new [] {bracketStyle})!=null,"bracketed system style delete protected");
        Check(PatternDefinitionPolicy.ValidateDeletedIds(new [] {"5"},new [] {"5","50"},new [] {"50","51"})==null,"owned graphics deletion allowed");
        Check(PatternDefinitionPolicy.ValidateDeletedIds(new [] {"5"},new [] {"5"},new [] {"50"})==null,"unused owned ID need not be deleted");
        Check(PatternDefinitionPolicy.ValidateDeletedIds(new [] {"5"},new [] {"5","50","99"},new [] {"50"})!=null,"arbitrary dependency rejected with owned IDs");
        Check(PatternDefinitionPolicy.ValidateDeletedIds(new [] {"5","6"},new [] {"5","50"},new [] {"50"})!=null,"requested ID still mandatory with owned IDs");
        Check(PatternDefinitionPolicy.ValidateDeletedIds(new [] {"5"},new [] {"50"},new [] {"50"})!=null,"owned ID cannot replace requested ID");
        var steel = D("81", "Steel", "Metal"); steel.ClassKey = PatternDefinitionPolicy.MaterialKey;
        var plastic = D("82", "Plastic", "Polymer"); plastic.ClassKey = PatternDefinitionPolicy.MaterialKey;
        var materials = new[] { steel, plastic };
        Check(PatternDefinitionPolicy.ValidateRename(materials, new[] { R(steel, "PLASTIC") }) != null,
            "Material names are unique across classes");
        Check(PatternDefinitionPolicy.ValidateRename(materials, new[] { R(steel, "New Steel") }) == null,
            "Material names can be changed");
        Check(PatternDefinitionPolicy.ValidateDelete(materials, new[] { steel }) != null,
            "Material editing does not allow a Pattern delete");
        Console.WriteLine("Pattern definition policy: "+checks+" checks passed."); return 0;
    }
}
