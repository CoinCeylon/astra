using System.Security.Cryptography;
public record PackageLabel(string Name,string Category,string Serving,string Ingredients,string[] Allergens, double? Sodium,double? Added,double? Sat,double? Kcal,double? Fat,double? Sugar,double? Protein,double? Carb)
{
    public bool Valid()
    {
        double?[] amounts=[Sodium,Added,Sat,Kcal,Fat,Sugar,Protein,Carb];
        return !string.IsNullOrWhiteSpace(Name)&&Name.Length<=90 && !string.IsNullOrWhiteSpace(Category)&&Category.Length<=40
            && !string.IsNullOrWhiteSpace(Serving)&&Serving.Length<=60 && !string.IsNullOrWhiteSpace(Ingredients)&&Ingredients.Length<=1500
            && Ingredients.Split(',').All(x=>!string.IsNullOrWhiteSpace(x)) && Allergens!=null && Allergens.All(Nutrition.Allergies.Contains)
            && amounts.All(x=>x is >=0 and <=100000) && Added<=Sugar && Sat<=Fat;
    }
    public int Save(Database db,string user)
    {
        int id=RandomNumberGenerator.GetInt32(1000,int.MaxValue);
        db.Transaction(()=>{
            while(db.Rows("SELECT id FROM products WHERE id=?",id).Count!=0)id=RandomNumberGenerator.GetInt32(1000,int.MaxValue);
            db.Exec("INSERT INTO products(id,name,category,serving,sodium,added,sat,kcal,fat,sugar,protein,carb,shape,top,word,owner_id) VALUES (?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?)",
                id,Name.Trim(),Category.Trim(),Serving.Trim(),Sodium!.Value,Added!.Value,Sat!.Value,Kcal!.Value,Fat!.Value,Sugar!.Value,Protein!.Value,Carb!.Value,"box","YOUR PACKAGE","LABEL",user);
            var parts=Ingredients.Split(',',StringSplitOptions.TrimEntries);
            for(int i=0;i<parts.Length;i++)
            {
                db.Exec("INSERT INTO ingredients VALUES (?) ON CONFLICT DO NOTHING",parts[i]);
                db.Exec("INSERT INTO product_ingredients VALUES (?,?,?)",id,i,parts[i]);
            }
            foreach(var a in Allergens.Distinct())db.Exec("INSERT INTO product_allergies VALUES (?,?)",id,a);
        });
        return id;
    }
}
