type Product = { id: number; name: string; price: number };

const status = document.querySelector<HTMLParagraphElement>('#status')!;
const list = document.querySelector<HTMLUListElement>('#products')!;

async function loadProducts() {
  try {
    const response = await fetch('/api/products');
    if (!response.ok) {
      throw new Error(`Catalog request failed (${response.status})`);
    }

    const products: Product[] = await response.json();
    const currency = new Intl.NumberFormat('en-US', { style: 'currency', currency: 'USD' });
    list.replaceChildren(...products.map(({ name, price }) => {
      const item = document.createElement('li');
      item.textContent = `${name} · ${currency.format(price)}`;
      return item;
    }));
    status.textContent = products.length ? '' : 'The catalog is empty.';
  } catch (error) {
    console.error('Could not load the Bazaar catalog', error);
    status.textContent = 'Could not load the catalog. Check the storefront API reference.';
  }
}

void loadProducts();
