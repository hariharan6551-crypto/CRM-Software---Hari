@model PosPageViewModel
@{
 ViewData["Title"]="POS & F&B Sales";
}
<div class="module-page">
 <div class="module-heading"><div><a asp-controller="Home" asp-action="Index" class="module-back">← Overview</a><p class="module-kicker">CLUBNEX VENUE OPERATIONS</p><h1>POS & F&B Sales</h1><p class="text-secondary mb-0">Sell venue food, beverages and merchandise using the venue inventory register.</p></div></div>
 @if(ViewBag.Success is string success){<div class="alert alert-success">@success</div>}
 @if(ViewBag.Error is string error){<div class="alert alert-danger">@error</div>}
 <div class="alert alert-warning">Payment is recorded only after the cashier confirms that cash, card or UPI has actually been received. This is not a connected payment gateway.</div>
 <div class="row g-3 mb-4"><div class="col-md-4"><div class="module-stat"><span>Today's paid orders</span><strong>@Model.TodayOrderCount</strong></div></div><div class="col-md-4"><div class="module-stat"><span>Sellable items</span><strong>@Model.Items.Count</strong></div></div><div class="col-md-4"><div class="module-stat"><span>Venues available</span><strong>@Model.Venues.Count</strong></div></div></div>
 <section class="card border-0 shadow-sm mb-4"><div class="card-body"><h2 class="h5 mb-3">New sale</h2>
 <form asp-action="Checkout" method="post" id="posForm" class="row g-3">@Html.AntiForgeryToken()
  <div class="col-md-4"><label class="form-label">Venue</label><select class="form-select" name="VenueId" id="posVenue" required><option value="">Select venue</option>@foreach(var v in Model.Venues){<option value="@v.Id">@v.Name</option>}</select></div>
  <div class="col-md-4"><label class="form-label">Currency (ISO 4217)</label><input class="form-control" name="CurrencyCode" maxlength="3" minlength="3" value="INR" required/></div>
  <div class="col-md-4"><label class="form-label">Payment method</label><select class="form-select" name="PaymentMethod"><option>Cash</option><option>Card</option><option>UPI</option></select></div>
  @if(Model.Members.Count>0){<div class="col-12"><label class="form-label">Member (optional)</label><select class="form-select" name="MemberId"><option value="">Visitor / non-member sale</option>@foreach(var m in Model.Members){<option value="@m.Id">@m.Name (@m.MemberNumber)</option>}</select></div>}
  <div class="col-12"><div class="d-flex justify-content-between align-items-center"><strong>Order items</strong><button type="button" class="btn btn-sm btn-outline-primary" id="addPosLine">Add item</button></div></div>
  <div class="col-12" id="posLines">
   <div class="row g-2 pos-line mb-2"><div class="col-md-8"><select class="form-select" name="Items[0].ItemId" required><option value="">Select item</option>@foreach(var i in Model.Items){<option value="@i.Id" data-venue="@i.VenueId" data-price="@i.Price">@i.Venue · @i.Name · @i.Sku · Stock @i.Stock · @i.Price</option>}</select></div><div class="col-md-3"><input class="form-control" type="number" name="Items[0].Quantity" min="0.001" step="0.001" value="1" required/></div><div class="col-md-1"><button class="btn btn-outline-danger remove-pos-line" type="button" disabled>×</button></div></div>
  </div>
  <div class="col-12"><p class="small text-secondary">Line items must belong to the selected venue. The server recalculates totals and checks stock inside a database transaction. Tax/discount configuration and payment-gateway processing are not enabled in this release.</p><button class="btn btn-primary" type="submit" disabled="@(Model.Items.Count==0||Model.Venues.Count==0)">Confirm payment & create receipt</button></div>
 </form></div></section>
 <section class="card border-0 shadow-sm"><div class="card-body"><h2 class="h5">Today's sales</h2>
 @if(Model.RecentOrders.Count==0){<p class="text-secondary mb-0">No POS orders recorded today.</p>}else{<div class="table-responsive"><table class="table table-hover align-middle"><thead><tr><th>Receipt</th><th>Venue</th><th>Member</th><th>Total</th><th>Method</th><th>Paid at</th></tr></thead><tbody>@foreach(var o in Model.RecentOrders){<tr><td><a asp-action="Receipt" asp-route-id="@o.Id">@o.OrderNumber</a></td><td>@o.Venue</td><td>@(o.MemberName??"Visitor")</td><td>@o.Currency @o.Total.ToString("N2")</td><td>@o.PaymentMethod</td><td>@o.PaidAt.ToLocalTime().ToString("dd MMM, h:mm tt")</td></tr>}</tbody></table></div>}
 </div></section>
</div>
@section Scripts {
<script>
(() => {
 const lines = document.getElementById('posLines');
 const venue = document.getElementById('posVenue');
 const add = document.getElementById('addPosLine');
 const refresh = () => {
   lines.querySelectorAll('.pos-line select').forEach(select => {
     const current = select.value;
     Array.from(select.options).forEach(option => {
       if (!option.value) return;
       option.hidden = !!venue.value && option.dataset.venue !== venue.value;
     });
     if (current && venue.value && select.selectedOptions[0]?.dataset.venue !== venue.value) select.value = '';
   });
 };
 venue.addEventListener('change', refresh);
 add.addEventListener('click', () => {
   const index = lines.querySelectorAll('.pos-line').length;
   const first = lines.querySelector('.pos-line');
   const row = first.cloneNode(true);
   row.querySelector('select').name = 'Items[' + index + '].ItemId';
   row.querySelector('select').value = '';
   row.querySelector('input').name = 'Items[' + index + '].Quantity';
   row.querySelector('input').value = '1';
   row.querySelector('button').disabled = false;
   lines.appendChild(row);
   refresh();
 });
 lines.addEventListener('click', event => {
   if (event.target.classList.contains('remove-pos-line') && lines.querySelectorAll('.pos-line').length > 1) {
     event.target.closest('.pos-line').remove();
     lines.querySelectorAll('.pos-line').forEach((row,index) => {
       row.querySelector('select').name = 'Items[' + index + '].ItemId';
       row.querySelector('input').name = 'Items[' + index + '].Quantity';
       row.querySelector('button').disabled = index === 0 && lines.querySelectorAll('.pos-line').length === 1;
     });
   }
 });
 refresh();
})();
</script>
}
