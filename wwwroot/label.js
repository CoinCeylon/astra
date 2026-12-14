function newLabel(){
    const nutrients=[['sodium','Sodium (mg)'],['added','Added sugars (g)'],['sat','Saturated fat (g)'],['kcal','Calories (kcal)'],['fat','Total fat (g)'],['sugar','Total sugars (g)'],['protein','Protein (g)'],['carb','Total carbohydrate (g)']];
    const textField=(key,name,max)=>'<label class="field">'+name+'<input name="'+key+'" required maxlength="'+max+'"></label>';
    modal('Add a package label','<form id="labelForm" class="stack"><p>Copy the values for one serving from the package. Enter zero only when the label reports zero. All eight nutrient amounts are required for scoring.</p>'+textField('name','Product name',90)+'<div class="formgrid"><label class="field">Category<select name="category">'+['Seafood','Snacks','Pantry','Beverages','Grains','Spreads','Dairy','Other'].map(x=>'<option>'+x+'</option>').join('')+'</select></label>'+textField('serving','Labelled serving (e.g. 30 g)',60)+'</div>'+textField('ingredients','Ingredients, in package order',1500)+'<div class="formgrid">'+nutrients.map(([k,n])=>'<label class="field">'+n+'<input required type="number" min="0" max="100000" step="any" name="'+k+'"></label>').join('')+'</div><fieldset><legend>Allergens declared on the label</legend><div class="checks">'+['Fish','Wheat','Soy','Peanut','Milk','Egg','Sesame','Tree nut','Shellfish'].map(x=>'<label><input type="checkbox" name="allergens" value="'+x+'"> '+x+'</label>').join('')+'</div></fieldset><button class="primary">Save and analyze</button></form>');
    $('#labelForm').onsubmit=async e=>{e.preventDefault();const form=e.target;await withForm(form,async()=>{
        const data=new FormData(form),label=Object.fromEntries(data);
        for(const [key] of nutrients)label[key]=Number(data.get(key));
        label.allergens=data.getAll('allergens');
        const saved=await api('/products','POST',label);
        await loadWorkspace();pid=saved.id;$('#dlg').close();render();toast('Package label saved');
    })};
}
