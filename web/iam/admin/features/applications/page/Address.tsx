import { Fragment } from 'react';

/** An address wraps after a dot or a slash, never inside a word. */
export const Address = ({ children }: { children: string }) =>
  children.split(/(?<=[./])(?=[^./])/).map((part, index) => (
    <Fragment key={index}>
      {index ? <wbr /> : null}
      {part}
    </Fragment>
  ));

export const AddressList = ({ addresses }: { addresses: string[] }) =>
  addresses.map((address) => (
    <div key={address}>
      <Address>{address}</Address>
    </div>
  ));
