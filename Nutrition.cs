using System.Globalization;
using System.Text.Json;

public record Product(int Id,string Name,string Category,string Serving,string Ingredients,double Sodium,double Added,double Sat,double Kcal,double Fat,double Sugar,double Protein,double Carb,string[] Allergens,string Shape,string Top,string Word);
public record Rule(string Key,string Label,double Dv,string Unit,string[] Conditions,string Why);
public record Profile(string Name,int Age,string Gender,double Height,double Weight,string Activity,string[] Conditions,string[] Allergies)
{
    public double Bmi => Math.Round(Weight/Math.Pow(Height/100,2),1);
    public bool Valid() => !string.IsNullOrWhiteSpace(Name) && Name.Length<=60 && Age is >=18 and <=120 && Height is >=70 and <=250 && Weight is >=20 and <=500 && Nutrition.Genders.Contains(Gender) && Nutrition.Activities.Contains(Activity) && Conditions!=null && Conditions.All(Nutrition.Conditions.Contains) && Allergies!=null && Allergies.All(Nutrition.Allergies.Contains);
}
public record Account(string Email,string Password);
public record Serving(Guid Id,DateOnly Day,int Pid,double Qty);

public static class Nutrition
{
    public static readonly string[] Conditions=["Hypertension","Diabetes","High cholesterol","Kidney disease","Obesity","Heart disease"];
    public static readonly string[] Allergies=["Fish","Wheat","Soy","Peanut","Milk","Egg","Sesame","Tree nut","Shellfish"];
    public static readonly string[] Genders=["Prefer not to say","Woman","Man","Nonbinary","Self-described"];
    public static readonly string[] Activities=["Sedentary","Light","Moderate","High","Very high"];
    static readonly JsonSerializerOptions Json=new(JsonSerializerDefaults.Web);
    static double Number(string s)=>double.Parse(s,CultureInfo.InvariantCulture);
    static string[] Names(Database db,string sql,params object[] args)=>db.Rows(sql,args).Select(r=>r[0]).ToArray();

    public static void Initialize(Database db,string folder)
    {
        foreach(var statement in File.ReadAllText(Path.Combine(folder,"schema.sql")).Split(';',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries)) db.Exec(statement);
        foreach(var c in Conditions) db.Exec("INSERT INTO conditions VALUES (?) ON CONFLICT DO NOTHING",c);
        foreach(var a in Allergies) db.Exec("INSERT INTO allergies VALUES (?) ON CONFLICT DO NOTHING",a);
        var products=JsonSerializer.Deserialize<Product[]>(File.ReadAllText(Path.Combine(folder,"catalog.json")),Json)!;
        foreach(var p in products)
        {
            db.Exec("INSERT INTO products(id,name,category,serving,sodium,added,sat,kcal,fat,sugar,protein,carb,shape,top,word) VALUES (?,?,?,?,?,?,?,?,?,?,?,?,?,?,?) ON CONFLICT DO NOTHING",p.Id,p.Name,p.Category,p.Serving,p.Sodium,p.Added,p.Sat,p.Kcal,p.Fat,p.Sugar,p.Protein,p.Carb,p.Shape,p.Top,p.Word);
            var names=p.Ingredients.Split(',',StringSplitOptions.TrimEntries);
            for(int i=0;i<names.Length;i++)
            {
                db.Exec("INSERT INTO ingredients VALUES (?) ON CONFLICT DO NOTHING",names[i]);
                db.Exec("INSERT INTO product_ingredients VALUES (?,?,?) ON CONFLICT DO NOTHING",p.Id,i,names[i]);
            }
            foreach(var a in p.Allergens) db.Exec("INSERT INTO product_allergies VALUES (?,?) ON CONFLICT DO NOTHING",p.Id,a);
        }
        var rules=JsonSerializer.Deserialize<Rule[]>(File.ReadAllText(Path.Combine(folder,"rules.json")),Json)!;
        foreach(var r in rules)
        {
            db.Exec("INSERT INTO risk_rules VALUES (?,?,?,?,?) ON CONFLICT DO NOTHING",r.Key,r.Label,r.Dv,r.Unit,r.Why);
            foreach(var c in r.Conditions) db.Exec("INSERT INTO rule_conditions VALUES (?,?) ON CONFLICT DO NOTHING",r.Key,c);
        }
    }

    public static Product[] Products(Database db,string user)
    {
        var ingredients=db.Rows("SELECT product_id,i.name FROM product_ingredients i JOIN products p ON p.id=i.product_id WHERE p.owner_id IS NULL OR p.owner_id=? ORDER BY product_id,position",user).ToLookup(x=>x[0],x=>x[1]);
        var allergens=db.Rows("SELECT product_id,a.name FROM product_allergies a JOIN products p ON p.id=a.product_id WHERE p.owner_id IS NULL OR p.owner_id=? ORDER BY a.name",user).ToLookup(x=>x[0],x=>x[1]);
        return db.Rows("SELECT id,name,category,serving,sodium,added,sat,kcal,fat,sugar,protein,carb,shape,top,word FROM products WHERE owner_id IS NULL OR owner_id=? ORDER BY id",user).Select(r=>new Product(int.Parse(r[0]),r[1],r[2],r[3],string.Join(", ",ingredients[r[0]]),Number(r[4]),Number(r[5]),Number(r[6]),Number(r[7]),Number(r[8]),Number(r[9]),Number(r[10]),Number(r[11]),allergens[r[0]].ToArray(),r[12],r[13],r[14])).ToArray();
    }
    public static Rule[] Rules(Database db)
    {
        var byKey=db.Rows("SELECT key,name FROM rule_conditions").ToLookup(r=>r[0],r=>r[1]);
        return db.Rows("SELECT key,label,dv,unit,why FROM risk_rules ORDER BY CASE key WHEN 'sodium' THEN 1 WHEN 'added' THEN 2 ELSE 3 END").Select(r=>new Rule(r[0],r[1],Number(r[2]),r[3],byKey[r[0]].ToArray(),r[4])).ToArray();
    }
    public static Profile? GetProfile(Database db,string user)
    {
        var r=db.Rows("SELECT name,age,gender,height,weight,activity FROM profiles WHERE user_id=?",user).SingleOrDefault();
        return r==null?null:new(r[0],int.Parse(r[1]),r[2],Number(r[3]),Number(r[4]),r[5],Names(db,"SELECT name FROM profile_conditions WHERE user_id=? ORDER BY name",user),Names(db,"SELECT name FROM profile_allergies WHERE user_id=? ORDER BY name",user));
    }
    public static void SaveProfile(Database db,string user,Profile p)
    {
        db.Transaction(()=>{
            db.Exec("INSERT INTO profiles VALUES (?,?,?,?,?,?,?) ON CONFLICT(user_id) DO UPDATE SET name=excluded.name,age=excluded.age,gender=excluded.gender,height=excluded.height,weight=excluded.weight,activity=excluded.activity",user,p.Name.Trim(),p.Age,p.Gender,p.Height,p.Weight,p.Activity);
            db.Exec("DELETE FROM profile_conditions WHERE user_id=?",user);
            db.Exec("DELETE FROM profile_allergies WHERE user_id=?",user);
            foreach(var name in p.Conditions.Distinct()) db.Exec("INSERT INTO profile_conditions VALUES (?,?)",user,name);
            foreach(var name in p.Allergies.Distinct()) db.Exec("INSERT INTO profile_allergies VALUES (?,?)",user,name);
        });
    }
    public static object Analyze(Product product,Profile profile,Rule[] rules)
    {
        var rows=rules.Select(r=>{
            double value=r.Key switch { "sodium"=>product.Sodium,"added"=>product.Added,"sat"=>product.Sat,_=>throw new InvalidDataException("Unknown nutrient") };
            double percent=value/r.Dv*100;
            var matches=r.Conditions.Intersect(profile.Conditions).ToArray();
            double baseline=percent<=5?percent*2:percent<20?10+(percent-5)*2:Math.Min(70,40+(percent-20)*0.8);
            int points=(int)Math.Round(baseline,MidpointRounding.AwayFromZero)+(matches.Length>0 && percent>5?20:0);
            return new {r.Key,r.Label,r.Unit,r.Dv,r.Why,value,percent,matches,points};
        }).ToArray();
        var hit=product.Allergens.Intersect(profile.Allergies).ToArray();
        int score=hit.Length>0?100:rows.Max(x=>x.points);
        string level=score<=20?"Low":score<=50?"Moderate":score<=80?"High":"Severe";
        return new {product.Id,rows,hit,score,level};
    }
}
